# Never built. The Postgres and RabbitMQ that ci.yml's folder and suite jobs run as service containers, pinned here so
# Dependabot's docker ecosystem proposes their updates: it reads no image inside a workflow expression. ci.yml names
# each reference again, as written here (CiServiceImagesTests), so a bump here fails until ci.yml says the same.
# A major (postgres 18, rabbitmq 5) is ignored there and taken by hand, with the compose files and the deploy images.
FROM postgres:17@sha256:2203e6282d9e7de7c24d7da234e2a744fb325df366a3fd8ed940e8abbee39527 AS postgres
FROM rabbitmq:4-management@sha256:dbaf95088210b885b305e338e846d8d2ce7a2659d4b4005da8da02b885a71671 AS rabbitmq
