# Never built. The Postgres and RabbitMQ that trax deploy runs beside the app (compose, kubernetes and podman), each
# pinned to the digest of its multi-arch index so an arm64 host pulls the same release as an amd64 one. The build copies
# each reference into the tool as it is (PinDeployImages in Trax.Cli.csproj), and Dependabot's docker ecosystem bumps
# the digests.
# A major (postgres 18, rabbitmq 5) is ignored there: it is an upgrade of the data, taken by hand.
FROM docker.io/library/postgres:17@sha256:97fb53376be3e4fb1a8a61421daa69dcc3bf2fa39bda3259f5245f9a455af1a9 AS postgres
FROM docker.io/library/rabbitmq:4@sha256:081a2fa04e33290157429b45fd6ec58ac4ed4007d7851fdc33d9d18f626699d7 AS rabbitmq
