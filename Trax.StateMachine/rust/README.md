# trax-state-machine

> Part of [Trax .NET](https://github.com/TraxSharp): one description of your app, for the whole team. Every part of the
> app has a place, so you only have to write what it does. [Docs](https://traxsharp.net/docs) · [Getting started](https://traxsharp.net/docs/getting-started) · [Repository](https://github.com/TraxSharp/Trax)

The state-machine engine in Rust. A machine is declared once in C# and exported as an IR; this crate builds the
machine from that IR and answers what the server would do with a trigger, byte for byte on the wire and code for
code on a refusal. It is pure (no I/O, no clock, no async) and has no dependencies, so the bindings for other
languages can be built on it. Every operation is total: a refusal is a value, never a panic. A custom handler
that panics is caught and refused with `INTERNAL_ERROR`, which needs the build that links the crate to unwind on
panic (`panic = "unwind"`, Rust's default). Under `panic = "abort"` such a panic ends the process. A `Value` built in
memory that nests deeper than `MAX_DEPTH` (512) is refused as its text would be, `INVALID_INPUT` for an input and
`INVALID_CONTEXT` for a context, and is written and dropped without recursion; check `Value::is_too_deep` before
cloning or comparing one a binding built.

## Install

Not published yet. Depend on it by path or by git:

```toml
[dependencies]
trax-state-machine = { git = "https://github.com/TraxSharp/Trax" }
```

## Example

```rust
use trax_state_machine::{Machine, Value};

let machine = Machine::from_ir_text(&std::fs::read_to_string("checkout.ir.json")?)?;
let draft = machine.rehydrate(&stored)?;
match machine.advance(&draft, "Pay", Some(&Value::parse(r#"{"receipt":null}"#)?)) {
    Ok(next) => save(machine.serialize(&next)),
    Err(refusal) => show(refusal.code.as_str()),
}
```

`trax-state-machine-client` (`client/`) is the client over it: `ServerMachineController` drives one instance a host
serves, predicting each event with the machine built from the manifest's IR, over `GraphQLMachineServer` (persisted
ids over HTTP, the change stream over graphql-transport-ws, on tokio). An event with an edge that rests on a custom
rule is sent with no prediction, since the client binds no handler. A trigger the machine does not declare as an event
is refused where it is sent, with the code `advance` gives it, and never reaches the host. A stream that ends without saying why is
subscribed again after `resubscribe_delays`; a socket or a stream the host refused (closed with 4401 or 4403, an
upgrade answered 401 or 403, or a stream error coded `AUTH_NOT_AUTHENTICATED`, `TRAX_AUTHORIZATION` or
`AUTH_NOT_AUTHORIZED`) is not, and stops the controller as `UNAUTHENTICATED` or `FORBIDDEN`, as does a stream error with
one of the caller's `terminal_stream_errors`, with its own code. A push, or a stream error in a `next` or an `error`,
coded `CLIENT_OUTDATED` stops it as `CLIENT_OUTDATED`. After `max_resubscribe_attempts` (5 by default; `None` keeps
trying) resubscribes in a row that deliver nothing (no change, gone or reload; a subscribe that goes out does not
count as one), the stream is lost: it delivers `StreamMessage::Ended` with
`StreamEndReason::Lost` and stops the controller as `STREAM_LOST` (`codes::STREAM_LOST`).
`StreamMessage::end_reason` names why any message that ends a stream ended (`Completed`, `Refused`, `Lost` or
`Failed`), the same four reasons as the TypeScript and C# clients. The controller's task runs on the tokio runtime `ServerMachineOptions::runtime` names, or the one it is built in, and may be called from any
thread once built. It is held to the client conformance kit, as the TypeScript and C# clients are.

`sync_to` brings the host to where a page that ran ahead of it is: a target state, the fields event, and the
navigation triggers. It plans with the engine's `plan` from what the host last confirmed, on the runtime's blocking
threads rather than the controller's task, sends one event at a time and plans again from each answer, reads the
instance once and plans again on a refusal a re-read can explain, and sends no more than twice the machine's states in
events. Once the host has confirmed the fields event in the target, a plan from there that is undetermined on the
fields trigger alone (it rests on a custom rule) settles synced. A later sync supersedes it, and a search still running for a sync that was superseded or settled gives up
(`plan_stoppable`). `MachineView::unsaved` is true while a
sync runs or after one that did not settle synced, for a page's leave guard.

`advance` takes the triggers a client sends, `apply_outcome` an invoked train's outcome and `apply_timer` a state's
timer. A custom rule is bound by name with `with_guard` or `with_reducer`; one with no handler fails, so the engine
leaves that step to the server.

`plan` finds the events that bring a snapshot to a state with a page's fields applied, for a page that ran ahead of
the server: breadth first, the fields event before the navigation triggers in the order given, at most twice the
machine's states deep and `MAX_PLAN_EXPANSIONS` snapshots wide, so every engine answers the same plan. It answers
`Plan` with the events, `Unreachable`, `Exceeded`, `Invalid`, or `Undetermined` when the only way on is an edge that
rests on a custom rule with no handler (`rests_on_unhandled_rule`), which the server has to decide. A snapshot or a
fields input built in memory that nests deeper than `MAX_DEPTH` is `Invalid` (`PlanInvalid::Context` or
`PlanInvalid::Input`, what `advance` refuses as `INVALID_CONTEXT` and `INVALID_INPUT`), before the search copies it.
`plan_stoppable` is `plan` with a flag another thread may set: the search reads it before each snapshot it expands,
and answers `None` once it is set.

## Where this fits

- [The IR format](https://traxsharp.net/docs/sdk-reference/statemachine-api/ir-format) this crate reads.
- [The canonical wire](https://traxsharp.net/docs/statemachine/canonical-wire) it writes.
- `../conformance/`, the kit it is held to, beside the C# and TypeScript engines.

## Contributing

Read [../AGENTS.md](../AGENTS.md) first. Nothing runs on the host here; the tests and the kit run in containers:

```bash
podman run --rm -v "$PWD/..":/src:Z -w /src/rust docker.io/library/rust:1.88.0-bookworm \
  sh -c 'rustup component add rustfmt clippy && cargo fmt --all --check && cargo clippy --workspace --all-targets -- -D warnings && cargo test --workspace && cargo build --release --workspace'
podman run --rm -v "$PWD/..":/src:Z -w /src docker.io/library/node:24-bookworm \
  sh -c 'node conformance/run.mjs --name rust --testee /src/rust/target/release/trax-state-machine-testee && node conformance/client/run.mjs --name rust --testee /src/rust/target/release/trax-state-machine-client-testee'
```

Run them from this directory. The testee speaks `../conformance/PROTOCOL.md` through the crate's public API only.

Each crate's public surface is committed (`tests/public-api.txt`, `client/tests/public-api.txt`) and a test compares
it. When they differ, the test prints the whole difference as a patch between `--- public-api patch ---` and
`--- end of patch ---`; after a deliberate change, save that patch and `git apply` it from the repository's root, then
commit the new snapshot with the change. In this workspace that is
`trax-test rust -- --test public_api 2>&1 | sed -n '/^--- public-api patch ---$/,/^--- end of patch ---$/{//!p}' | git apply`
(once per crate that changed). A checkout with cargo can instead run the tests with `TRAX_UPDATE_PUBLIC_API=1`, which
writes the snapshots in place. A new client member also gets its row in the table under "The client surface" in
`../conformance/client/PROTOCOL.md`.

## License

MIT. There is no commercial edition, and there will not be one.
