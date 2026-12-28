//! The Rust client as a client-conformance testee (`Trax.StateMachine/conformance/client/PROTOCOL.md`): a
//! `ServerMachineController` over a `GraphQLMachineServer`, predicting with the machine built from the IR the
//! transcript gives, driven through the crate's public API only. Each request is handed to the client as it arrives
//! and answered when it settles.

use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::Arc;
use std::time::{Duration, SystemTime};

use tokio::io::{AsyncBufReadExt, AsyncWriteExt, BufReader};
use tokio::sync::Mutex;
use trax_state_machine::{Map, PlanEvent, PlanInvalid, Value};
use trax_state_machine_client::{
    GraphQLMachineServer, GraphQLMachineServerOptions, MachineStatus, MachineView, ManifestDocument, Provided,
    SendOutcome, ServerMachineController, ServerMachineOptions, SyncOutcome,
};

type Out = Arc<Mutex<tokio::io::Stdout>>;

/// The client one `open` built, with the server it was built over, which a discard goes through, and its request ids.
struct Opened {
    controller: ServerMachineController,
    server: GraphQLMachineServer,
    count: Arc<AtomicU64>,
    /// The open request, which a `build` overrides.
    request: Value,
}

impl Opened {
    fn next_request_id(&self) -> String {
        next_request_id(&self.count)
    }
}

// Request ids count r1, r2, ... from each open, so the host can tell which request is which.
fn next_request_id(count: &AtomicU64) -> String {
    format!("r{}", count.fetch_add(1, Ordering::Relaxed) + 1)
}

/// The name the kit's allowlist of what a client may lack knows this client by.
const CLIENT: &str = "rust";

/// What the client lacks, from PROTOCOL.md's allowlist: its view is a watch channel the caller reads, with no callback
/// that could throw.
const LACKS: [&str; 1] = ["change-listener"];

#[tokio::main]
async fn main() {
    let out: Out = Arc::new(Mutex::new(tokio::io::stdout()));
    let mut lines = BufReader::new(tokio::io::stdin()).lines();
    let mut controller: Option<Opened> = None;
    // Whether the headers each request is given panic (PROTOCOL.md, headers), shared by every server built.
    let headers_panic = Arc::new(AtomicBool::new(false));

    while let Ok(Some(line)) = lines.next_line().await {
        let Ok(request) = Value::parse(&line) else { continue };
        let id = request.get("id").cloned().unwrap_or(Value::Null);
        let op = request.get("op").and_then(|o| o.as_str()).unwrap_or("").to_owned();
        match op.as_str() {
            "open" => {
                controller = None;
                headers_panic.store(false, Ordering::Relaxed);
                let answer = match open(&request, &headers_panic) {
                    Ok(opened) => {
                        controller = Some(opened);
                        object([
                            ("opened", Value::Bool(true)),
                            ("client", Value::from(CLIENT)),
                            ("lacks", Value::Array(LACKS.iter().map(|l| Value::from(*l)).collect())),
                        ])
                    }
                    // A client refusing cleartext to another host refuses to be built, before it sends anything.
                    Err(error) if error.contains("not over TLS") => object([
                        ("opened", Value::Bool(false)),
                        ("client", Value::from(CLIENT)),
                        ("code", Value::from("INSECURE_TRANSPORT")),
                    ]),
                    Err(error) => object([("error", Value::from(error))]),
                };
                write(&out, id, answer).await;
            }
            "dispose" | "end" => {
                controller = None;
                let answer = if op == "dispose" {
                    object([("disposed", Value::Bool(true))])
                } else {
                    Map::new()
                };
                write(&out, id, answer).await;
                if op == "end" {
                    return;
                }
            }
            _ => {
                let Some(opened) = &controller else {
                    write(&out, id, object([("error", Value::from("no client is open"))])).await;
                    continue;
                };
                let client = &opened.controller;
                match op.as_str() {
                    "view" => write(&out, id, view_of(&client.view())).await,
                    "build" => {
                        // The open request with the build's members over it, built and dropped unstarted.
                        let mut merged = opened.request.as_object().cloned().unwrap_or_default();
                        if let Some(members) = request.as_object() {
                            for (key, value) in members {
                                if key != "id" && key != "op" {
                                    merged.insert(key.clone(), value.clone());
                                }
                            }
                        }
                        let answer = match open(&Value::Object(merged), &headers_panic) {
                            Ok(built) => {
                                built.controller.dispose();
                                object([("built", Value::Bool(true))])
                            }
                            Err(error) => object([
                                ("built", Value::Bool(false)),
                                (
                                    "code",
                                    Value::from(if error.contains("not over TLS") {
                                        "INSECURE_TRANSPORT"
                                    } else {
                                        "INVALID_OPTION"
                                    }),
                                ),
                            ]),
                        };
                        write(&out, id, answer).await;
                    }
                    "headers" => {
                        let throws = request.get("throws").and_then(|t| t.as_bool()) == Some(true);
                        headers_panic.store(throws, Ordering::Relaxed);
                        write(&out, id, object([("throws", Value::Bool(throws))])).await;
                    }
                    "start" => {
                        let started = client.start();
                        let out = out.clone();
                        tokio::spawn(async move {
                            started.await;
                            write(&out, id, object([("settled", Value::Bool(true))])).await;
                        });
                    }
                    "send" | "retry" => {
                        let settled: std::pin::Pin<Box<dyn std::future::Future<Output = SendOutcome> + Send>> =
                            if op == "send" {
                                let trigger = request.get("trigger").and_then(|t| t.as_str()).unwrap_or("").to_owned();
                                let input = if request.get("tooDeep").and_then(|t| t.as_str()) == Some("input") {
                                    Some(nested_too_deep())
                                } else {
                                    request.get("input").filter(|i| !i.is_null()).cloned()
                                };
                                Box::pin(client.send(trigger, input))
                            } else {
                                Box::pin(client.retry())
                            };
                        let out = out.clone();
                        tokio::spawn(async move {
                            let outcome = settled.await;
                            write(&out, id, outcome_of(&outcome)).await;
                        });
                    }
                    "sync" => {
                        let target = request.get("target").and_then(|t| t.as_str()).unwrap_or("").to_owned();
                        let too_deep = request.get("tooDeep").and_then(|t| t.as_str()) == Some("input");
                        let fields = request.get("fields").filter(|f| !f.is_null()).map(|f| {
                            PlanEvent::new(
                                f.get("trigger").and_then(|t| t.as_str()).unwrap_or(""),
                                if too_deep {
                                    Some(nested_too_deep())
                                } else {
                                    f.get("input").cloned()
                                },
                            )
                        });
                        let navigation = request
                            .get("navigation")
                            .and_then(|n| n.as_array())
                            .map(|n| n.iter().filter_map(|t| t.as_str().map(str::to_owned)).collect())
                            .unwrap_or_default();
                        let settled = client.sync_to(target, fields, navigation);
                        let out = out.clone();
                        tokio::spawn(async move {
                            let outcome = settled.await;
                            write(&out, id, sync_outcome_of(&outcome)).await;
                        });
                    }
                    "can" => {
                        let trigger = request.get("trigger").and_then(|t| t.as_str()).unwrap_or("");
                        let input = request.get("input").filter(|i| !i.is_null());
                        write(
                            &out,
                            id,
                            object([("can", Value::Bool(client.can_send(trigger, input)))]),
                        )
                        .await;
                    }
                    "available" => {
                        let mut triggers = client.available_triggers();
                        triggers.sort();
                        let triggers = triggers.into_iter().map(Value::from).collect();
                        write(&out, id, object([("triggers", Value::Array(triggers))])).await;
                    }
                    "discard" => {
                        // The controller has no discard of its own: an app discards through the server it built, under
                        // a request id it mints.
                        let Some(instance) = client.view().id.clone() else {
                            write(&out, id, object([("error", Value::from("no instance to discard"))])).await;
                            continue;
                        };
                        let server = opened.server.clone();
                        let request_id = opened.next_request_id();
                        let out = out.clone();
                        tokio::spawn(async move {
                            let answer = match server.discard(&instance, &request_id).await {
                                Ok(None) => object([("outcome", Value::from("discarded"))]),
                                Ok(Some(problem)) => object([
                                    (
                                        "outcome",
                                        Value::from(if problem.code == "TRANSPORT_ERROR" {
                                            "failed"
                                        } else {
                                            "refused"
                                        }),
                                    ),
                                    ("code", Value::from(problem.code.as_str())),
                                ]),
                                Err(_) => object([
                                    ("outcome", Value::from("failed")),
                                    ("code", Value::from("TRANSPORT_ERROR")),
                                ]),
                            };
                            write(&out, id, answer).await;
                        });
                    }
                    _ => write(&out, id, object([("unsupported", Value::Bool(true))])).await,
                }
            }
        }
    }
}

// 600 arrays nested one in another, built in memory (PROTOCOL.md, sync, tooDeep): no reader takes the text.
fn nested_too_deep() -> Value {
    let mut deep = Value::Array(Vec::new());
    for _ in 1..600 {
        deep = Value::Array(vec![deep]);
    }
    deep
}

fn open(request: &Value, headers_panic: &Arc<AtomicBool>) -> Result<Opened, String> {
    let text = |key: &str| request.get(key).and_then(|v| v.as_str()).map(str::to_owned);
    // A negative number has no Duration or usize: the option's type refuses it before the client is built.
    let numbers = ["maxResponseSize", "requestTimeout", "connectTimeout", "idleTimeout"]
        .iter()
        .filter_map(|key| request.get(key).and_then(|v| v.as_f64()))
        .chain(
            ["retryDelays", "resubscribeDelays"]
                .iter()
                .filter_map(|key| request.get(key).and_then(|d| d.as_array()))
                .flatten()
                .filter_map(|n| n.as_f64()),
        );
    if numbers.into_iter().any(|n| n < 0.0) {
        return Err("a negative option has no value of its type".to_owned());
    }
    // Delays the open request does not give are left unset, so the client's defaults are in force, as an app's would be.
    let delays = |key: &str| -> Option<Vec<Duration>> {
        request.get(key).and_then(|d| d.as_array()).map(|d| {
            d.iter()
                .filter_map(|n| n.as_f64())
                .map(|ms| Duration::from_millis(ms as u64))
                .collect()
        })
    };
    let documents = request
        .get("documents")
        .and_then(|d| d.as_array())
        .ok_or("no documents")?
        .iter()
        .map(|d| ManifestDocument {
            id: d.get("id").and_then(|v| v.as_str()).unwrap_or("").to_owned(),
            operation: d.get("operation").and_then(|v| v.as_str()).unwrap_or("").to_owned(),
            document: d.get("document").and_then(|v| v.as_str()).unwrap_or("").to_owned(),
        })
        .collect();
    let mut server_options = GraphQLMachineServerOptions::new(
        text("endpoint").ok_or("no endpoint")?,
        text("socket").ok_or("no socket")?,
        text("machine").ok_or("no machine")?,
        documents,
    );
    server_options.resubscribe_delays = delays("resubscribeDelays");
    if let Some(codes) = request.get("terminalStreamErrors").and_then(|c| c.as_array()) {
        server_options.terminal_stream_errors = codes.iter().filter_map(|c| c.as_str()).map(str::to_owned).collect();
    }
    if let Some(max) = request.get("maxResponseSize").and_then(|v| v.as_f64()) {
        // One limit holds an HTTP answer and a socket message alike.
        server_options.max_message_size = max as usize;
    }
    if let Some(ms) = request.get("requestTimeout").and_then(|v| v.as_f64()) {
        server_options.request_timeout = Duration::from_millis(ms as u64);
    }
    if let Some(ms) = request.get("connectTimeout").and_then(|v| v.as_f64()) {
        server_options.connect_timeout = Duration::from_millis(ms as u64);
    }
    if let Some(ms) = request.get("idleTimeout").and_then(|v| v.as_f64()) {
        server_options.idle_timeout = Duration::from_millis(ms as u64);
    }
    // Stands for the headers an app gives each request, a token it refreshes: while the transcript has them throw,
    // asking for them panics.
    let panics = headers_panic.clone();
    server_options.headers = Some(Arc::new(move || -> Provided<reqwest::header::HeaderMap> {
        if panics.load(Ordering::Relaxed) {
            panic!("the headers provider threw");
        }
        Box::pin(async { Ok(Default::default()) })
    }));
    server_options.allow_insecure_transport =
        request.get("allowInsecureTransport").and_then(|v| v.as_bool()) == Some(true);
    let server = GraphQLMachineServer::new(server_options).map_err(|e| e.to_string())?;
    let count = Arc::new(AtomicU64::new(0));
    let mut options = ServerMachineOptions::new(
        request.get("ir").cloned().ok_or("no ir")?,
        text("irHash").ok_or("no irHash")?,
        server.clone(),
    );
    options.id = text("instance");
    options.start_input = request.get("startInput").filter(|i| !i.is_null()).cloned();
    let minted = count.clone();
    // The call numbered throwingRequestId panics and mints nothing.
    let throwing_at = request
        .get("throwingRequestId")
        .and_then(|n| n.as_f64())
        .map(|n| n as u64);
    let mut calls = 0u64;
    options.new_request_id = Some(Box::new(move || {
        calls += 1;
        if Some(calls) == throwing_at {
            panic!("the request id minter threw");
        }
        next_request_id(&minted)
    }));
    options.retry_delays = delays("retryDelays");
    if let Some(now) = request.get("now").and_then(|n| n.as_str()) {
        let at = instant(now).ok_or_else(|| format!("now '{now}' is not a UTC instant"))?;
        options.now = Some(Arc::new(move || at));
    }
    let controller = ServerMachineController::new(options).map_err(|e| e.to_string())?;
    Ok(Opened {
        controller,
        server,
        count,
        request: request.clone(),
    })
}

fn view_of(view: &MachineView) -> Map {
    let opt = |s: &Option<String>| s.as_deref().map(Value::from).unwrap_or(Value::Null);
    object([
        (
            "status",
            Value::from(match view.status {
                MachineStatus::Loading => "loading",
                MachineStatus::Ready => "ready",
                MachineStatus::Stopped => "stopped",
            }),
        ),
        ("instance", opt(&view.id)),
        (
            "state",
            view.snapshot
                .as_ref()
                .map(|s| Value::from(s.state.as_str()))
                .unwrap_or(Value::Null),
        ),
        (
            "context",
            view.snapshot
                .as_ref()
                .map(|s| Value::Object(s.context.clone()))
                .unwrap_or(Value::Null),
        ),
        (
            "confirmed",
            view.confirmed
                .as_ref()
                .map(|c| {
                    Value::Object(object([
                        ("state", Value::from(c.state.as_str())),
                        ("context", Value::Object(c.context.clone())),
                    ]))
                })
                .unwrap_or(Value::Null),
        ),
        ("rowId", opt(&view.row_id)),
        (
            "revision",
            view.revision.map(|r| Value::Number(r as f64)).unwrap_or(Value::Null),
        ),
        ("dueAt", opt(&view.due_at)),
        ("pending", Value::Bool(view.pending)),
        (
            "problem",
            view.problem
                .as_ref()
                .map(|p| Value::from(p.code.as_str()))
                .unwrap_or(Value::Null),
        ),
        (
            "error",
            view.error
                .as_ref()
                .map(|e| Value::from(e.code.as_str()))
                .unwrap_or(Value::Null),
        ),
        (
            "deleted",
            view.error
                .as_ref()
                .and_then(|e| e.deleted)
                .map(Value::Bool)
                .unwrap_or(Value::Null),
        ),
        ("unsaved", Value::Bool(view.unsaved)),
    ])
}

fn outcome_of(outcome: &SendOutcome) -> Map {
    match outcome {
        SendOutcome::Confirmed(s) => object([
            ("outcome", Value::from("confirmed")),
            ("state", Value::from(s.state.as_str())),
            (
                "revision",
                s.revision.map(|r| Value::Number(r as f64)).unwrap_or(Value::Null),
            ),
        ]),
        SendOutcome::Refused(p) => object([
            ("outcome", Value::from("refused")),
            ("code", Value::from(p.code.as_str())),
        ]),
        SendOutcome::Failed(p) => object([
            ("outcome", Value::from("failed")),
            ("code", Value::from(p.code.as_str())),
        ]),
        SendOutcome::Stopped(e) => object([
            ("outcome", Value::from("stopped")),
            ("code", Value::from(e.code.as_str())),
        ]),
    }
}

fn sync_outcome_of(outcome: &SyncOutcome) -> Map {
    let named = |name: &str| object([("outcome", Value::from(name))]);
    let coded = |name: &str, code: &str| object([("outcome", Value::from(name)), ("code", Value::from(code))]);
    match outcome {
        SyncOutcome::Synced { snapshot, revision } => object([
            ("outcome", Value::from("synced")),
            ("state", Value::from(snapshot.state.as_str())),
            (
                "revision",
                revision.map(|r| Value::Number(r as f64)).unwrap_or(Value::Null),
            ),
        ]),
        SyncOutcome::Superseded => named("superseded"),
        SyncOutcome::Unreachable => named("unreachable"),
        SyncOutcome::Exceeded => named("exceeded"),
        SyncOutcome::Invalid(PlanInvalid::Target(target)) => object([
            ("outcome", Value::from("invalid")),
            ("target", Value::from(target.as_str())),
        ]),
        SyncOutcome::Invalid(PlanInvalid::Trigger(trigger)) => object([
            ("outcome", Value::from("invalid")),
            ("trigger", Value::from(trigger.as_str())),
        ]),
        SyncOutcome::Invalid(PlanInvalid::Context) => coded("invalid", "INVALID_CONTEXT"),
        SyncOutcome::Invalid(PlanInvalid::Input) => coded("invalid", "INVALID_INPUT"),
        SyncOutcome::Refused(p) => coded("refused", &p.code),
        SyncOutcome::Failed(p) => coded("failed", &p.code),
        SyncOutcome::Stopped(e) => coded("stopped", &e.code),
    }
}

fn object<const N: usize>(members: [(&str, Value); N]) -> Map {
    members.into_iter().map(|(k, v)| (k.into(), v)).collect()
}

async fn write(out: &Out, id: Value, mut answer: Map) {
    answer.insert("id".into(), id);
    let line = Value::Object(answer).to_json() + "\n";
    let mut out = out.lock().await;
    let _ = out.write_all(line.as_bytes()).await;
    let _ = out.flush().await;
}

// A UTC instant written `YYYY-MM-DDTHH:MM:SSZ`, the form a transcript's `now` takes, as a clock reading.
fn instant(text: &str) -> Option<SystemTime> {
    let b = text.as_bytes();
    if b.len() != 20 || b[4] != b'-' || b[7] != b'-' || b[10] != b'T' || b[13] != b':' || b[16] != b':' || b[19] != b'Z'
    {
        return None;
    }
    let num = |from: usize, to: usize| text.get(from..to)?.parse::<i64>().ok();
    let (y, m, d) = (num(0, 4)?, num(5, 7)?, num(8, 10)?);
    let seconds = num(11, 13)? * 3600 + num(14, 16)? * 60 + num(17, 19)?;
    // Days from 1970-01-01 to the date, by the civil calendar.
    let (y, m) = if m <= 2 { (y - 1, m + 9) } else { (y, m - 3) };
    let era = y.div_euclid(400);
    let year = y - era * 400;
    let day = (153 * m + 2) / 5 + d - 1;
    let days = era * 146_097 + year * 365 + year / 4 - year / 100 + day - 719_468;
    let total = u64::try_from(days * 86_400 + seconds).ok()?;
    Some(SystemTime::UNIX_EPOCH + Duration::from_secs(total))
}
