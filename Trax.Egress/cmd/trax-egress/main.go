// Command trax-egress holds a pod's outbound traffic to a list of names. It is one image with six commands:
//
//	rules   apply the nftables rules to the pod's network namespace and exit (needs NET_ADMIN, runs as root)
//	hold    apply rules that let nothing out and drop what waits for the sidecar, and exit (the init container
//	        where run serves)
//	serve   run the resolver and the proxy (runs as the egress uid, no capabilities)
//	run     listen, rules, then give up root and every capability, then serve (for compose, where there is no
//	        init container, and podman, where the sidecar is an ordinary container)
//	ready   exit 0 when the resolver and the proxy are listening (a startup probe or a healthcheck)
//	check   probe from inside the namespace that the list holds (run as the app's uid, never the egress's)
//
// The list is read from TRAX_EGRESS_ALLOW, TRAX_EGRESS_ALLOW_FILE and TRAX_EGRESS_POSTGRES by every command, so
// the rules, the sidecar and the check cannot disagree about it.
package main

import (
	"bytes"
	"context"
	"errors"
	"fmt"
	"net"
	"net/netip"
	"os"
	"os/signal"
	"strconv"
	"syscall"
	"time"

	"github.com/TraxSharp/Trax/Trax.Egress/internal/allow"
	"github.com/TraxSharp/Trax/Trax.Egress/internal/check"
	"github.com/TraxSharp/Trax/Trax.Egress/internal/logx"
	"github.com/TraxSharp/Trax/Trax.Egress/internal/peers"
	"github.com/TraxSharp/Trax/Trax.Egress/internal/privs"
	"github.com/TraxSharp/Trax/Trax.Egress/internal/proxy"
	"github.com/TraxSharp/Trax/Trax.Egress/internal/resolvconf"
	"github.com/TraxSharp/Trax/Trax.Egress/internal/resolver"
	"github.com/TraxSharp/Trax/Trax.Egress/internal/rules"
)

// The egress's own uid and gid, and the loopback ports its resolver and proxy listen on. trax deploy renders the
// same numbers; an app must not run as this uid, since the rules let it out.
const (
	UID       = 61000
	GID       = 61000
	DNSPort   = 15053
	ProxyPort = 15001
)

// How often serve looks for another process in the pod running as its uid.
const peerScan = time.Second

// version is set at build time.
var version = "dev"

func main() {
	if len(os.Args) < 2 {
		usage()
		os.Exit(2)
	}
	var err error
	switch os.Args[1] {
	case "rules":
		err = applyRules()
	case "hold":
		err = applyHold()
	case "serve":
		err = serve(nil)
	case "run":
		err = run()
	case "ready":
		err = ready()
	case "check":
		err = runCheck()
	case "version":
		fmt.Println(version)
	default:
		usage()
		os.Exit(2)
	}
	if err != nil {
		fmt.Fprintf(os.Stderr, "trax-egress %s: %v\n", os.Args[1], err)
		os.Exit(1)
	}
}

func usage() {
	fmt.Fprintln(os.Stderr, "usage: trax-egress rules|hold|serve|run|ready|check|version")
}

func applyRules() error {
	list, err := allow.Read()
	if err != nil {
		return err
	}
	rc, err := resolvconf.Read()
	if err != nil {
		return err
	}
	script, err := rules.Render(rules.Config{
		UID:         UID,
		DNSPort:     DNSPort,
		ProxyPort:   ProxyPort,
		Nameservers: rc.Nameservers,
		Pinned:      list.Pinned(),
	})
	if err != nil {
		return err
	}
	var out bytes.Buffer
	if err := rules.Apply(script, &out); err != nil {
		return err
	}
	fmt.Fprintf(os.Stderr, "trax-egress: rules applied for %d entries\n%s", len(list.Entries), out.String())
	for _, e := range list.Entries {
		fmt.Fprintf(os.Stderr, "trax-egress: allow %s\n", e)
	}
	return nil
}

func applyHold() error {
	script, err := rules.Hold(rules.Config{UID: UID, DNSPort: DNSPort, ProxyPort: ProxyPort})
	if err != nil {
		return err
	}
	var out bytes.Buffer
	if err := rules.Apply(script, &out); err != nil {
		return err
	}
	fmt.Fprintf(os.Stderr, "trax-egress: holding every connection until the sidecar's rules replace these\n%s", out.String())
	return nil
}

// listeners are the resolver's and the proxy's sockets.
type listeners struct {
	dnsPackets []net.PacketConn
	dnsStreams []net.Listener
	proxy      net.Listener
}

func listen() (*listeners, error) {
	pcs, dls, err := resolver.Listen(DNSPort)
	if err != nil {
		return nil, err
	}
	pl, err := proxy.Listen(ProxyPort)
	if err != nil {
		for _, pc := range pcs {
			pc.Close()
		}
		for _, l := range dls {
			l.Close()
		}
		return nil, err
	}
	return &listeners{dnsPackets: pcs, dnsStreams: dls, proxy: pl}, nil
}

func (l *listeners) close() {
	for _, pc := range l.dnsPackets {
		pc.Close()
	}
	for _, s := range l.dnsStreams {
		s.Close()
	}
	l.proxy.Close()
}

// run listens before it applies the rules: under podman the app starts beside this container, not after it, and
// a lookup the rules redirect to a port nothing listens on yet is refused at once. Bound first, what the app sends
// waits in the sockets' queues until serve reads it.
func run() error {
	l, err := listen()
	if err != nil {
		return err
	}
	if err := applyRules(); err != nil {
		l.close()
		return err
	}
	if err := privs.Drop(UID, GID); err != nil {
		l.close()
		return fmt.Errorf("could not give up root: %w", err)
	}
	return serve(l)
}

// serve runs the resolver and the proxy on l, or on sockets of its own when l is nil.
func serve(l *listeners) error {
	if l != nil {
		defer l.close()
	}
	if os.Getuid() != UID {
		return fmt.Errorf("serve runs as uid %d, the one the rules let out; it is running as %d", UID, os.Getuid())
	}
	if err := privs.NoCapabilities(); err != nil {
		return err
	}
	// The rules let this uid out unredirected, so no other process in the pod may run as it. The pod shares one PID
	// namespace, so the app's processes are visible here; serve refuses to start beside one, and stops if one
	// appears later (the app starts after the sidecar).
	scan := func() ([]peers.Process, error) { return peers.Foreign("/proc", UID, os.Getpid()) }
	if err := peers.Refuse(scan); err != nil {
		return err
	}
	list, err := allow.Read()
	if err != nil {
		return err
	}
	rc, err := resolvconf.Read()
	if err != nil {
		return err
	}
	log := &logx.Limited{PerSecond: 20, Out: os.Stderr, Now: time.Now}

	policy := resolver.Policy{Names: map[string]bool{}, Short: map[string]bool{}, Search: rc.Search}
	for _, n := range list.Names() {
		policy.Names[n] = true
	}
	for _, e := range list.Entries {
		if e.Kind == allow.TCP && e.Host != "" {
			policy.Short[e.Host] = true
		}
	}
	dns := &resolver.Resolver{
		Policy:   policy,
		Upstream: resolver.Nameservers{Addrs: rc.Nameservers, Timeout: 3 * time.Second},
		Refused:  func(name string) { log.Printf("refused to resolve %q", name) },
	}
	lookup := &net.Resolver{PreferGo: true}
	p := &proxy.Proxy{
		List: list,
		Resolve: func(ctx context.Context, host string) ([]netip.Addr, error) {
			return lookup.LookupNetIP(ctx, "ip4", host)
		},
		Dial: func(ctx context.Context, network, address string) (net.Conn, error) {
			var d net.Dialer
			return d.DialContext(ctx, network, address)
		},
		OriginalDst:  proxy.OriginalDst,
		Log:          log.Printf,
		HelloTimeout: 10 * time.Second,
		DialTimeout:  10 * time.Second,
	}

	ctx, stop := signal.NotifyContext(context.Background(), syscall.SIGTERM, syscall.SIGINT)
	defer stop()
	if l == nil {
		if l, err = listen(); err != nil {
			return err
		}
		defer l.close()
	}
	pcs, dls, pl := l.dnsPackets, l.dnsStreams, l.proxy
	errs := make(chan error, 2*len(pcs)+2)
	go func() { errs <- peers.Watch(ctx, peerScan, scan) }()
	if os.Getpid() == 1 {
		// Under compose the app joins this container's PID namespace, where this process is the first: what the app
		// leaves behind is reparented here and must be reaped. serve starts no child of its own.
		go reap(ctx)
	}
	for i := range pcs {
		pc, l := pcs[i], dls[i]
		go func() { errs <- dns.ServeUDP(ctx, pc) }()
		go func() { errs <- dns.ServeTCP(ctx, l) }()
	}
	go func() { errs <- p.Serve(ctx, pl) }()
	fmt.Fprintf(os.Stderr, "trax-egress %s: serving %d entries (resolver :%d, proxy :%d)\n",
		version, len(list.Entries), DNSPort, ProxyPort)
	select {
	case <-ctx.Done():
	case err = <-errs:
	}
	return err
}

// reap waits for every child that exits, as the first process of a PID namespace must.
func reap(ctx context.Context) {
	children := make(chan os.Signal, 1)
	signal.Notify(children, syscall.SIGCHLD)
	defer signal.Stop(children)
	for {
		for {
			pid, err := syscall.Wait4(-1, nil, syscall.WNOHANG, nil)
			if pid <= 0 || err != nil {
				break
			}
		}
		select {
		case <-ctx.Done():
			return
		case <-children:
		}
	}
}

func ready() error {
	for _, port := range []int{DNSPort, ProxyPort} {
		c, err := net.DialTimeout("tcp4", net.JoinHostPort("127.0.0.1", strconv.Itoa(port)), time.Second)
		if err != nil {
			return fmt.Errorf("nothing listens on %d yet", port)
		}
		c.Close()
	}
	return nil
}

func runCheck() error {
	if os.Getuid() == UID {
		return errors.New("the check must run as the app does; the egress's own uid is let out and would prove nothing")
	}
	list, err := allow.Read()
	if err != nil {
		return err
	}
	deny, err := check.ParseDeny(os.Getenv(check.EnvDeny))
	if err != nil {
		return err
	}
	outside, err := check.ParseOutside(os.Getenv(check.EnvOutside))
	if err != nil {
		return err
	}
	results := check.Run(context.Background(), check.Probes(list, deny, outside))
	if !check.Report(os.Stdout, results) {
		return errors.New("a probe did not do what it must")
	}
	return nil
}
