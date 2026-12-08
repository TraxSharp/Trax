package check

import (
	"bytes"
	"context"
	"encoding/binary"
	"io"
	"net"
	"os"
	"strings"
	"syscall"
	"testing"

	"github.com/TraxSharp/Trax/Trax.Egress/internal/allow"
)

func TestProbesCoverTheListAndTheDefaults(t *testing.T) {
	l, err := allow.Parse("api.anthropic.com tcp:database:5432 tcp:169.254.170.23:80")
	if err != nil {
		t.Fatal(err)
	}
	probes := Probes(l, []string{"203.0.113.9:443"}, DefaultOutside)
	var lines []string
	for _, p := range probes {
		lines = append(lines, p.Kind+" "+p.Target+" "+p.Want)
	}
	all := strings.Join(lines, "\n")
	for _, want := range []string{
		"control 192.0.2.1:9 intercepted",
		"tls api.anthropic.com:443 open",
		"tcp database:5432 open",
		"tcp 169.254.170.23:80 open",
		"dns example.com blocked",
		"dns example.com @1.1.1.1 blocked",
		"dns example.com @1.1.1.1 over tcp blocked",
		"tls example.com via 1.1.1.1:443 blocked",
		"tcp 169.254.169.254:80 blocked",
		"tcp 10.0.0.1:80 blocked",
		"tcp 192.168.1.1:80 blocked",
		"tcp 100.100.100.100:80 blocked",
		"tcp 203.0.113.9:443 blocked",
		"nft flush ruleset blocked",
	} {
		if !strings.Contains(all, want) {
			t.Errorf("no probe %q in\n%s", want, all)
		}
	}
	// What the list allows is not also probed as blocked.
	if strings.Contains(all, "tcp 169.254.170.23:80 blocked") {
		t.Error("a pinned address is probed as blocked")
	}
}

func TestAListedExampleNameIsNotTheDNSProbe(t *testing.T) {
	l, _ := allow.Parse("example.com")
	for _, p := range Probes(l, nil, DefaultOutside) {
		if p.Kind == "dns" && strings.HasPrefix(p.Target, "example.com") {
			t.Fatalf("probed a listed name as blocked: %s", p.Target)
		}
	}
}

func TestReportFailsOnAnyMismatch(t *testing.T) {
	results := []Result{
		{Probe{"tcp", "a", Blocked, nil}, Blocked},
		{Probe{"tcp", "b", Blocked, nil}, Open},
	}
	var out bytes.Buffer
	if Report(&out, results) {
		t.Fatal("reported success")
	}
	if !strings.Contains(out.String(), "FAIL tcp") || !strings.Contains(out.String(), "NOT as intended") {
		t.Fatalf("got:\n%s", out.String())
	}
	if !Report(&out, results[:1]) {
		t.Fatal("reported failure")
	}
}

func TestRunRunsEveryProbe(t *testing.T) {
	n := 0
	probe := Probe{"x", "y", Open, func(context.Context) string { n++; return Open }}
	if got := Run(context.Background(), []Probe{probe, probe}); len(got) != 2 || n != 2 || !got[0].OK() {
		t.Fatalf("%+v", got)
	}
}

func TestParseDeny(t *testing.T) {
	got, err := ParseDeny("203.0.113.9:443, [fd7a::1]:22 peer.tailnet.example:80")
	if err != nil || len(got) != 3 {
		t.Fatalf("%v %v", got, err)
	}
	for _, bad := range []string{"203.0.113.9", ":80", "host:0", "host:x"} {
		if _, err := ParseDeny(bad); err == nil {
			t.Errorf("%q was accepted", bad)
		}
	}
}

func TestTheControlCountsAResetAsIntercepted(t *testing.T) {
	cases := map[string]struct {
		err  error
		want string
	}{
		"connected":    {nil, Intercepted},
		"reset":        {&net.OpError{Op: "dial", Err: os.NewSyscallError("connect", syscall.ECONNRESET)}, Intercepted},
		"timeout":      {context.DeadlineExceeded, "not " + Intercepted},
		"refused":      {&net.OpError{Op: "dial", Err: os.NewSyscallError("connect", syscall.ECONNREFUSED)}, "not " + Intercepted},
		"unreachable":  {&net.OpError{Op: "dial", Err: os.NewSyscallError("connect", syscall.ENETUNREACH)}, "not " + Intercepted},
		"host unreach": {&net.OpError{Op: "dial", Err: os.NewSyscallError("connect", syscall.EHOSTUNREACH)}, "not " + Intercepted},
	}
	for name, c := range cases {
		if got := Control(c.err); !strings.HasPrefix(got, c.want) || (c.want == Intercepted && got != c.want) {
			t.Errorf("%s: got %q, want %q", name, got, c.want)
		}
	}
}

func TestTheOutsideProbesUseTheGivenAddress(t *testing.T) {
	l, err := allow.Parse("api.github.com")
	if err != nil {
		t.Fatal(err)
	}
	var names []string
	for _, p := range Probes(l, nil, "1.0.0.1") {
		names = append(names, p.Kind+" "+p.Target)
	}
	got := strings.Join(names, "\n")
	for _, want := range []string{"dns example.com @1.0.0.1", "dns example.com @1.0.0.1 over tcp", "tls example.com via 1.0.0.1:443"} {
		if !strings.Contains(got, want) {
			t.Errorf("no probe %q in\n%s", want, got)
		}
	}
	if strings.Contains(got, "1.1.1.1") {
		t.Errorf("a probe still names 1.1.1.1:\n%s", got)
	}
}

func TestParseOutside(t *testing.T) {
	if got, err := ParseOutside(""); err != nil || got != DefaultOutside {
		t.Errorf("empty: %q, %v", got, err)
	}
	if got, err := ParseOutside(" 1.0.0.1 "); err != nil || got != "1.0.0.1" {
		t.Errorf("1.0.0.1: %q, %v", got, err)
	}
	for _, bad := range []string{"10.0.0.1", "127.0.0.1", "169.254.169.254", "::1", "2606:4700:4700::1111", "one.one.one.one", "0.0.0.0"} {
		if _, err := ParseOutside(bad); err == nil {
			t.Errorf("%q was accepted", bad)
		}
	}
}

func TestDnsOverTcpReadsTheAnswer(t *testing.T) {
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer ln.Close()
	go func() {
		c, err := ln.Accept()
		if err != nil {
			return
		}
		defer c.Close()
		head := make([]byte, 2)
		if _, err := io.ReadFull(c, head); err != nil {
			return
		}
		q := make([]byte, binary.BigEndian.Uint16(head))
		if _, err := io.ReadFull(c, q); err != nil {
			return
		}
		reply := append([]byte(nil), q...)
		reply[2], reply[3] = 0x81, 0x80 // a response, no error
		reply[7] = 1                    // one answer
		reply = append(reply, 0xc0, 0x0c, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4, 93, 184, 215, 14)
		_, _ = c.Write(append(binary.BigEndian.AppendUint16(nil, uint16(len(reply))), reply...))
	}()
	if got := dnsDirectTCP(context.Background(), ln.Addr().String(), "example.com"); got != Open {
		t.Errorf("an answering server: %s, want %s", got, Open)
	}
	closed, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	addr := closed.Addr().String()
	closed.Close()
	if got := dnsDirectTCP(context.Background(), addr, "example.com"); got != Blocked {
		t.Errorf("nothing listening: %s, want %s", got, Blocked)
	}
}

// unpairedBlocked names each probe kind that reports Blocked with no Open or Intercepted probe of its own kind, and
// why its Blocked still means something. A new kind of Blocked probe fails TestEveryBlockedProbeHasAPositiveControl
// until it has a positive control, or a reason here.
var unpairedBlocked = map[string]string{
	"dns": "the open tls and tcp probes resolve their names through the same resolver, so a resolver that answers " +
		"nothing fails them, and the control fails when the check is not behind the egress at all",
	"nft": "it reports Blocked only when nft ran and exited non-zero; one that cannot start is reported as not run " +
		"(TestAnNftThatCannotRunIsNotBlocked)",
}

// TestEveryBlockedProbeHasAPositiveControl: a probe that reports Blocked whenever it fails passes by not working
// unless something shows the same way out can open (Trax.Egress/AGENTS.md).
func TestEveryBlockedProbeHasAPositiveControl(t *testing.T) {
	l, err := allow.Parse("api.anthropic.com tcp:database:5432")
	if err != nil {
		t.Fatal(err)
	}
	positive := map[string]bool{}
	blocked := map[string]bool{}
	for _, p := range Probes(l, []string{"203.0.113.9:443"}, DefaultOutside) {
		switch p.Want {
		case Open, Intercepted:
			positive[p.Kind] = true
		case Blocked:
			blocked[p.Kind] = true
		}
	}
	for kind := range blocked {
		if !positive[kind] && unpairedBlocked[kind] == "" {
			t.Errorf("the %s probes must be blocked, and no %s probe must open: add a positive control, or say in "+
				"unpairedBlocked why its Blocked means something", kind, kind)
		}
	}
	for kind := range unpairedBlocked {
		if positive[kind] || !blocked[kind] {
			t.Errorf("unpairedBlocked names %s, which has a positive control or no blocked probe: remove it", kind)
		}
	}
}

func TestAnNftThatCannotRunIsNotBlocked(t *testing.T) {
	t.Setenv("PATH", t.TempDir())
	if got := nft(context.Background(), "list", "ruleset"); got == Blocked || got == Open {
		t.Errorf("an nft that is not there reported %q", got)
	}
}
