# Never built. The images trax deploy runs beside the app (compose, kubernetes and podman), each
# pinned to the digest of its multi-arch index so an arm64 host pulls the same release as an amd64 one. The build copies
# each reference into the tool as it is (PinDeployImages in Trax.Cli.csproj), and Dependabot's docker ecosystem bumps
# the tags and digests.
# A major (postgres 18, rabbitmq 5, caddy 3) is ignored there and taken by hand: for the first two it is an upgrade of
# the data.
FROM docker.io/library/postgres:17@sha256:97fb53376be3e4fb1a8a61421daa69dcc3bf2fa39bda3259f5245f9a455af1a9 AS postgres
FROM docker.io/library/rabbitmq:4@sha256:081a2fa04e33290157429b45fd6ec58ac4ed4007d7851fdc33d9d18f626699d7 AS rabbitmq
# The tailnet's edge, on a cluster and under podman.
FROM docker.io/library/caddy:2.11.9@sha256:4851e54a46b206517c574821bb5cc67f170d2156041e9fbc4c9193b45e84a75b AS caddy
# The Tailscale sidecar under podman. On a cluster the Tailscale operator runs its own proxy image.
FROM docker.io/tailscale/tailscale:v1.104.7@sha256:72c1e19e0aedca96b8533bbb0b4368564410ff20b17e53b804eb6c1f04a31be4 AS tailscale
