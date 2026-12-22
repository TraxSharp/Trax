# Never built. The images trax deploy runs beside the app (compose, kubernetes and podman), each
# pinned to the digest of its multi-arch index so an arm64 host pulls the same release as an amd64 one. The build copies
# each reference into the tool as it is (PinDeployImages in Trax.Cli.csproj), and Dependabot's docker ecosystem bumps
# the tags and digests.
# A major (postgres 18, rabbitmq 5, caddy 3) is ignored there and taken by hand: for the first two it is an upgrade of
# the data.
FROM docker.io/library/postgres:17@sha256:97fb53376be3e4fb1a8a61421daa69dcc3bf2fa39bda3259f5245f9a455af1a9 AS postgres
FROM docker.io/library/rabbitmq:4@sha256:adbc4978c0a963c7318bae4ba862473c9ed50d0383c647d27ee22de5af5e13e8 AS rabbitmq
# The tailnet's edge, on a cluster and under podman.
FROM docker.io/library/caddy:2.11.9@sha256:ba5419d52b77fc3e52d78418342ed27f009d9d36dbae790d12a5dfbbde1b4ab7 AS caddy
# The Tailscale sidecar under podman. On a cluster the Tailscale operator runs its own proxy image.
FROM docker.io/tailscale/tailscale:v1.106.6@sha256:b6f00ab1c0a8423591e587847c58ac21f64c043fc644a161a7f85791dbd94f45 AS tailscale
