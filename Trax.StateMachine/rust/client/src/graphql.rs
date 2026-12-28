//! The [`MachineServer`] over a host's typed `machines` root: each operation is a persisted document of the host's
//! client manifest, sent by its id with its values as variables, and the change stream is the machine's
//! `<machine>Changed` subscription, subscribed by its id over graphql-transport-ws.

use std::cell::Cell;
use std::collections::{HashMap, HashSet};
use std::future::Future;
use std::panic::AssertUnwindSafe;
use std::pin::Pin;
use std::sync::Arc;
use std::time::Duration;

use futures_util::{FutureExt, SinkExt, StreamExt};
use reqwest::header::HeaderMap;
use tokio::task::JoinHandle;
use tokio_tungstenite::tungstenite::client::IntoClientRequest;
use tokio_tungstenite::tungstenite::http::HeaderValue;
use tokio_tungstenite::tungstenite::protocol::frame::coding::CloseCode;
use tokio_tungstenite::tungstenite::protocol::{CloseFrame, WebSocketConfig};
use tokio_tungstenite::tungstenite::Message;
use tokio_tungstenite::{MaybeTlsStream, WebSocketStream};
use trax_state_machine::{Map, Value};

use crate::controller::{codes, deeper_than_stored, too_deep_message, without_nulls};
use crate::server::{
    DueAt, EventRequest, MachineServer, ServerAnswer, ServerProblem, ServerSnapshot, StreamEndReason, StreamMessage,
    StreamSink, Subscription, TransportError,
};

/// One persisted document of the host's client manifest.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ManifestDocument {
    /// The id a client sends in place of the document.
    pub id: String,
    /// The operation: `start`, `get`, `discard`, `changed`, or an event's field (`addItem`).
    pub operation: String,
    /// The document's text, which declares the variables it takes.
    pub document: String,
}

/// What a provider answers with: a future, run once each time the value is needed.
pub type Provided<T> = Pin<Box<dyn Future<Output = Result<T, TransportError>> + Send>>;

/// The `connection_init` payload, asked for on every connection so a rotating token stays fresh; `None` sends none.
/// An error fails that connection, which is tried again after the resubscribe delays.
pub type ConnectionParams = Arc<dyn Fn() -> Provided<Option<Value>> + Send + Sync>;

/// Headers asked for on every request and every socket's upgrade, so a rotating token stays fresh. An error fails
/// that request as a [`TransportError`].
pub type RequestHeaders = Arc<dyn Fn() -> Provided<HeaderMap> + Send + Sync>;

/// How a [`GraphQLMachineServer`] reaches its host.
pub struct GraphQLMachineServerOptions {
    /// The host's GraphQL endpoint (`https://host/trax/graphql`). It must be `https` unless its host is loopback or
    /// `allow_insecure_transport` is set.
    pub endpoint: String,
    /// The host's socket endpoint (`wss://host/trax/graphql`). It must be `wss` unless its host is loopback or
    /// `allow_insecure_transport` is set.
    pub socket: String,
    /// The machine's id (`checkout`).
    pub machine: String,
    /// The machine's persisted documents, from the host's manifest, the push (`changed`) included.
    pub documents: Vec<ManifestDocument>,
    /// The builder of the client the HTTP requests (`start`, events, reads) go through, for a proxy, certificates or
    /// timeouts of your own; a default one when `None`. The server builds it to follow no redirect, whatever the
    /// builder set, and, for an `https` endpoint, to send nothing but `https`. A redirect, or an answer from another
    /// origin than the endpoint's, fails the request as a [`TransportError`].
    ///
    /// The change stream does not use it. Its socket connects to `socket` directly, through no proxy, and trusts only
    /// the Mozilla roots bundled with `webpki-roots`, not the system's store or a certificate added here. A host whose
    /// certificate chains to a private CA answers HTTP requests made with such a builder while every socket fails to
    /// connect and is tried again after the resubscribe delays.
    pub http: Option<reqwest::ClientBuilder>,
    /// Headers for each request and each socket's upgrade, asked for every time: how a host authenticates a request.
    pub headers: Option<RequestHeaders>,
    /// The `connection_init` payload, asked for on every connection: how a host authenticates a socket.
    pub connection_params: Option<ConnectionParams>,
    /// Delays before subscribing again after a stream that ended without saying why. The last repeats, and they start
    /// over once a stream has delivered a second snapshot. Each wait is drawn uniformly between half of its delay and
    /// all of it, so clients the host dropped together do not all come back at once. A socket the host refused (closed with 4401 or 4403, an upgrade
    /// answered 401 or 403, or a stream error with an authorization code or one of `terminal_stream_errors`) is not
    /// subscribed again: the stream delivers [`StreamMessage::Refused`] and ends. A delay past 2^31 - 1 ms is refused.
    pub resubscribe_delays: Option<Vec<Duration>>,
    /// How many times in a row a dropped stream is subscribed again without the new stream delivering anything (a
    /// change, gone or a reload) before the stream ends as [`StreamEndReason::Lost`]: the stream delivers
    /// [`StreamMessage::Ended`] coded `STREAM_LOST`, and the controller stops on it. The count starts over each time
    /// a stream delivers; a subscribe that goes out, or a stream the host ends with errors before it delivers, does
    /// not start it over. [`DEFAULT_MAX_RESUBSCRIBE_ATTEMPTS`] (5) by default; `None` subscribes again for as long
    /// as the stream is followed, and `Some(0)` ends it at the first drop.
    pub max_resubscribe_attempts: Option<usize>,
    /// How long a socket may take to connect and be acknowledged before the attempt counts as failed and is tried
    /// again after the resubscribe delays. [`DEFAULT_CONNECT_TIMEOUT`] (10 seconds) by default; zero or past 2^31 - 1
    /// ms is refused.
    pub connect_timeout: Duration,
    /// How long one request may take, from sending it to reading the last byte of its answer, before it fails as a
    /// [`TransportError`]. [`DEFAULT_REQUEST_TIMEOUT`] (30 seconds) by default; zero or past 2^31 - 1 ms is refused.
    pub request_timeout: Duration,
    /// How long an acknowledged socket may stay silent before it is given up and subscribed again after the
    /// resubscribe delays, so a connection dropped without a close (a NAT that forgot it) is noticed. Halfway through
    /// the silence the client sends a `ping`, which a live host answers with a `pong`. [`DEFAULT_IDLE_TIMEOUT`] (60
    /// seconds) by default; zero or past 2^31 - 1 ms is refused.
    pub idle_timeout: Duration,
    /// The largest response body, and the largest socket message or frame, the host may send, in bytes. A larger
    /// response fails its request as a [`TransportError`]; a larger message ends the stream, which is subscribed again.
    /// [`DEFAULT_MAX_MESSAGE_SIZE`] (16 MiB) by default; zero is refused.
    pub max_message_size: usize,
    /// Accepts an `http` endpoint or a `ws` socket on a host that is not loopback. Off by default: whatever
    /// authenticates the client would travel in cleartext.
    pub allow_insecure_transport: bool,
    /// The codes of a stream error that end the stream for good, beside the host's authorization codes
    /// (`TRAX_AUTHORIZATION`, `AUTH_NOT_AUTHORIZED`, `AUTH_NOT_AUTHENTICATED`). A `next` or `error` whose first error
    /// carries one is not subscribed again: the stream delivers [`StreamMessage::Refused`] with that code and the
    /// error's message, and the controller stops on it. Empty by default.
    pub terminal_stream_errors: Vec<String>,
    /// The tokio runtime each subscription's task runs on. `None` takes the runtime `new` is called from, or failing
    /// that the one `subscribe` is called from; a subscription asked for outside any is refused rather than panicking.
    pub runtime: Option<tokio::runtime::Handle>,
}

impl GraphQLMachineServerOptions {
    /// Options for one machine's documents at `endpoint` and `socket`, with every other choice left to its default.
    pub fn new(
        endpoint: impl Into<String>,
        socket: impl Into<String>,
        machine: impl Into<String>,
        documents: Vec<ManifestDocument>,
    ) -> Self {
        GraphQLMachineServerOptions {
            endpoint: endpoint.into(),
            socket: socket.into(),
            machine: machine.into(),
            documents,
            http: None,
            headers: None,
            connection_params: None,
            resubscribe_delays: None,
            max_resubscribe_attempts: Some(DEFAULT_MAX_RESUBSCRIBE_ATTEMPTS),
            connect_timeout: DEFAULT_CONNECT_TIMEOUT,
            request_timeout: DEFAULT_REQUEST_TIMEOUT,
            idle_timeout: DEFAULT_IDLE_TIMEOUT,
            max_message_size: DEFAULT_MAX_MESSAGE_SIZE,
            allow_insecure_transport: false,
            terminal_stream_errors: Vec::new(),
            runtime: None,
        }
    }
}

type Socket = WebSocketStream<MaybeTlsStream<tokio::net::TcpStream>>;

/// The largest response body or socket message a host may send, in bytes, by default: 16 MiB.
pub const DEFAULT_MAX_MESSAGE_SIZE: usize = 16 * 1024 * 1024;

/// How long a socket may take to connect and be acknowledged before the attempt counts as failed, by default.
pub const DEFAULT_CONNECT_TIMEOUT: Duration = Duration::from_secs(10);

/// How long one request may take before it fails, by default.
pub const DEFAULT_REQUEST_TIMEOUT: Duration = Duration::from_secs(30);

/// How long an acknowledged socket may stay silent before it is given up, by default.
pub const DEFAULT_IDLE_TIMEOUT: Duration = Duration::from_secs(60);

/// The default delays before subscribing again after a stream ended without a reason.
pub const DEFAULT_RESUBSCRIBE_DELAYS: [Duration; 3] =
    [Duration::from_secs(1), Duration::from_secs(2), Duration::from_secs(5)];

/// How many times in a row a dropped stream is subscribed again before it ends as [`StreamEndReason::Lost`], by
/// default.
pub const DEFAULT_MAX_RESUBSCRIBE_ATTEMPTS: usize = 5;

// The longest delay a retry or a resubscribe may wait, and the longest timeout, 2^31 - 1 ms: the longest a timer waits
// in every client's language.
pub(crate) const MAX_DELAY: Duration = Duration::from_millis(2_147_483_647);

/// Why a [`GraphQLMachineServer`] could not be built.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ConfigError(pub String);

impl std::fmt::Display for ConfigError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str(&self.0)
    }
}

impl std::error::Error for ConfigError {}

struct Document {
    id: String,
    variables: HashSet<String>,
}

/// The [`MachineServer`] over a host's typed `machines` root. A refusal is an answer, and so is `CLIENT_OUTDATED` or
/// `SERVER_OUTDATED`, the host's answer to a document of another version; any other GraphQL error, a status that is
/// not success, or a request that does not complete is a [`TransportError`]. A clone shares the original's HTTP
/// client and documents, so an app can keep one to discard through after handing the other to a controller.
#[derive(Clone)]
pub struct GraphQLMachineServer {
    inner: Arc<Inner>,
}

struct Inner {
    http: reqwest::Client,
    endpoint: String,
    endpoint_url: reqwest::Url,
    socket: String,
    machine: String,
    field: String,
    push_field: String,
    documents: HashMap<String, Document>,
    changed: String,
    headers: Option<RequestHeaders>,
    connection_params: Option<ConnectionParams>,
    resubscribe_delays: Vec<Duration>,
    max_resubscribe_attempts: Option<usize>,
    connect_timeout: Duration,
    request_timeout: Duration,
    idle_timeout: Duration,
    max_message_size: usize,
    terminal_stream_errors: HashSet<String>,
    runtime: Option<tokio::runtime::Handle>,
    // Where each resubscribe delay's jitter comes from: a number in [0, 1]. Tests pass one of their own.
    random: fn() -> f64,
}

impl GraphQLMachineServer {
    /// Builds the server for one machine. Refuses a machine with no documents, or none for `changed`, an endpoint or
    /// socket that is not over TLS on a host that is not loopback unless `allow_insecure_transport` is set, and an
    /// option no limit or timer can honour: a timeout or a message size of zero, or a timeout or a resubscribe delay
    /// past 2^31 - 1 ms.
    pub fn new(options: GraphQLMachineServerOptions) -> Result<Self, ConfigError> {
        // The socket's TLS needs a process-wide crypto provider; another one already installed is kept. rustls
        // deprecates ring's provider because it has no post-quantum key exchange, which it never had here either;
        // moving to aws-lc-rs adds crates and a C build, and is a change of its own.
        #[allow(deprecated)]
        let _ = rustls::crypto::ring::default_provider().install_default();
        require_secure(&options.endpoint, "https", options.allow_insecure_transport)?;
        require_secure(&options.socket, "wss", options.allow_insecure_transport)?;
        for (name, timeout) in [
            ("request_timeout", options.request_timeout),
            ("connect_timeout", options.connect_timeout),
            ("idle_timeout", options.idle_timeout),
        ] {
            if timeout.is_zero() {
                return Err(ConfigError(format!(
                    "The {name} is zero, which leaves no time to wait. Give it a positive duration."
                )));
            }
            if timeout > MAX_DELAY {
                return Err(ConfigError(format!(
                    "The {name} {} ms is past {} ms, the longest a client waits.",
                    timeout.as_millis(),
                    MAX_DELAY.as_millis()
                )));
            }
        }
        if options.max_message_size == 0 {
            return Err(ConfigError(
                "The max_message_size is zero, which reads no answer. Give it a positive size.".to_owned(),
            ));
        }
        if let Some(delay) = options.resubscribe_delays.iter().flatten().find(|d| **d > MAX_DELAY) {
            return Err(ConfigError(format!(
                "The resubscribe delay {} ms is past {} ms, the longest delay a client waits.",
                delay.as_millis(),
                MAX_DELAY.as_millis()
            )));
        }
        if options.documents.is_empty() {
            return Err(ConfigError(format!(
                "The machine '{}' has no persisted documents. Export the host's client manifest and pass its \
                 documents: a client sends only the ids the host registered.",
                options.machine
            )));
        }
        let documents: HashMap<String, Document> = options
            .documents
            .iter()
            .map(|d| {
                (
                    d.operation.clone(),
                    Document {
                        id: d.id.clone(),
                        variables: declared_variables(&d.document),
                    },
                )
            })
            .collect();
        let changed = documents.get("changed").map(|d| d.id.clone()).ok_or_else(|| {
            ConfigError(format!(
                "The documents of '{}' have no changed document. Export them again from the host's manifest.",
                options.machine
            ))
        })?;
        let field = machine_field(&options.machine);
        let endpoint_url = reqwest::Url::parse(&options.endpoint)
            .map_err(|e| ConfigError(format!("The endpoint is not an absolute URL: {e}.")))?;
        // Set last, so no builder a caller gives can follow a redirect.
        let http = options
            .http
            .unwrap_or_else(reqwest::Client::builder)
            .redirect(reqwest::redirect::Policy::none())
            .https_only(!options.allow_insecure_transport && endpoint_url.scheme() == "https")
            .build()
            .map_err(|e| ConfigError(format!("The HTTP client could not be built: {}", e.without_url())))?;
        let delays = match options.resubscribe_delays {
            Some(delays) if !delays.is_empty() => delays,
            _ => DEFAULT_RESUBSCRIBE_DELAYS.to_vec(),
        };
        Ok(GraphQLMachineServer {
            inner: Arc::new(Inner {
                http,
                endpoint: options.endpoint,
                endpoint_url,
                socket: options.socket,
                push_field: format!("{field}Changed"),
                field,
                machine: options.machine,
                documents,
                changed,
                headers: options.headers,
                connection_params: options.connection_params,
                resubscribe_delays: delays,
                max_resubscribe_attempts: options.max_resubscribe_attempts,
                connect_timeout: options.connect_timeout,
                request_timeout: options.request_timeout,
                idle_timeout: options.idle_timeout,
                max_message_size: options.max_message_size,
                terminal_stream_errors: options.terminal_stream_errors.into_iter().collect(),
                runtime: options.runtime.or_else(|| tokio::runtime::Handle::try_current().ok()),
                random: random_unit,
            }),
        })
    }

    // The server with `random` as the source of the resubscribe delays' jitter.
    #[cfg(test)]
    fn with_random(mut self, random: fn() -> f64) -> Self {
        Arc::get_mut(&mut self.inner).expect("a server not yet shared").random = random;
        self
    }

    /// Deletes one of the caller's instances. One already gone, or never the caller's, is answered discarded too, so
    /// a retry is harmless. `Ok(None)` when it is gone; otherwise the refusal. An answer that neither says the instance
    /// was discarded nor gives a problem does not say it is gone: it is a [`TransportError`].
    pub async fn discard(&self, id: &str, request_id: &str) -> Result<Option<ServerProblem>, TransportError> {
        match self
            .inner
            .post(
                "discard",
                &[
                    ("id", Some(Value::from(id))),
                    ("requestId", Some(Value::from(request_id))),
                ],
            )
            .await?
        {
            Posted::Refused(problem) => Ok(Some(problem)),
            Posted::Answer(answer) => {
                if let Some(problem) = answer.as_ref().and_then(|a| a.get("problem")).and_then(problem_of) {
                    return Ok(Some(problem));
                }
                match answer
                    .as_ref()
                    .and_then(|a| a.get("discarded"))
                    .and_then(|d| d.as_bool())
                {
                    Some(true) => Ok(None),
                    _ => Err(TransportError(
                        "The server answered the discard without saying the instance was discarded.".to_owned(),
                    )),
                }
            }
        }
    }
}

enum Posted {
    Answer(Option<Value>),
    Refused(ServerProblem),
}

impl Inner {
    // One operation, by its persisted id, with the values its document declares as variables.
    async fn post(&self, operation: &str, values: &[(&str, Option<Value>)]) -> Result<Posted, TransportError> {
        let Some(document) = self.documents.get(operation) else {
            return Ok(Posted::Refused(ServerProblem {
                code: codes::CLIENT_OUTDATED.to_owned(),
                message: format!(
                    "There is no document for '{}.{operation}': the documents are of another version of the machine.",
                    self.machine
                ),
            }));
        };
        let mut variables = Map::new();
        for (name, value) in values {
            if let Some(value) = value {
                if document.variables.contains(*name) {
                    variables.insert((*name).into(), value.clone());
                }
            }
        }
        let mut body = Map::new();
        body.insert("id".into(), Value::from(document.id.as_str()));
        body.insert("variables".into(), Value::Object(variables));

        // The whole exchange, asking for the headers, sending and reading the answer, within the request timeout: a
        // host or a token refresh that never answers fails the request rather than holding it forever.
        let exchange = async {
            let mut request = self
                .http
                .post(&self.endpoint)
                .header("content-type", "application/json")
                .header("accept", "application/json");
            if let Some(headers) = &self.headers {
                request = request.headers(headers().await?);
            }
            let request = request.body(Value::Object(body).to_json());
            let mut response = request.send().await.map_err(transport_error)?;
            let status = response.status();
            // A redirect is not followed, and an answer a client reached by following one is not the endpoint's.
            if status.is_redirection() {
                return Err(TransportError(format!(
                    "The server answered with a redirect ({}), which is not followed.",
                    status.as_u16()
                )));
            }
            if response.url().origin() != self.endpoint_url.origin() {
                return Err(TransportError(
                    "The request was redirected to another origin than the endpoint's, so its answer is not read."
                        .to_owned(),
                ));
            }
            // Read up to the limit, whether or not the host said the length up front.
            let too_large = || {
                TransportError(format!(
                    "The server answered with a body larger than {} bytes.",
                    self.max_message_size
                ))
            };
            if response
                .content_length()
                .is_some_and(|n| n > self.max_message_size as u64)
            {
                return Err(too_large());
            }
            let mut bytes = Vec::new();
            while let Some(chunk) = response.chunk().await.map_err(transport_error)? {
                if bytes.len() + chunk.len() > self.max_message_size {
                    return Err(too_large());
                }
                bytes.extend_from_slice(&chunk);
            }
            Ok::<_, TransportError>((status, bytes))
        };
        // A headers provider that panics fails the request as one that did not get through.
        let exchange = AssertUnwindSafe(exchange).catch_unwind().map(|caught| {
            caught.unwrap_or_else(|_| Err(TransportError("The request panicked before it was sent.".to_owned())))
        });
        let (status, bytes) = tokio::time::timeout(self.request_timeout, exchange)
            .await
            .map_err(|_| {
                TransportError(format!(
                    "The server did not answer within {} ms.",
                    self.request_timeout.as_millis()
                ))
            })??;
        let text = String::from_utf8_lossy(&bytes);
        let answered = Value::parse(&text).ok();

        // A GraphQL error with a code is the host's to answer with whatever status it chose.
        if let Some(error) = answered
            .as_ref()
            .and_then(|a| a.get("errors"))
            .and_then(|e| e.as_array())
            .and_then(|e| e.first())
        {
            let code = error
                .get("extensions")
                .and_then(|x| x.get("code"))
                .and_then(|c| c.as_str());
            let message = error
                .get("message")
                .and_then(|m| m.as_str())
                .unwrap_or("The server refused the request.");
            if let Some(code) = code.filter(|c| *c == codes::CLIENT_OUTDATED || *c == codes::SERVER_OUTDATED) {
                return Ok(Posted::Refused(ServerProblem {
                    code: code.to_owned(),
                    message: message.to_owned(),
                }));
            }
            return Err(TransportError(message.to_owned()));
        }
        if !status.is_success() {
            return Err(TransportError(format!("The server answered {status}.")));
        }
        let answered = answered.ok_or_else(|| TransportError("The server's answer is not JSON.".to_owned()))?;
        let answer = answered
            .get("data")
            .and_then(|d| d.get("machines"))
            .and_then(|m| m.get(&self.field))
            .and_then(|f| f.get(operation))
            .filter(|a| !a.is_null())
            .cloned();
        Ok(Posted::Answer(answer))
    }

    async fn run(&self, operation: &str, values: &[(&str, Option<Value>)]) -> Result<ServerAnswer, TransportError> {
        match self.post(operation, values).await? {
            Posted::Refused(problem) => Ok(ServerAnswer::Refused(problem)),
            Posted::Answer(None) => Err(TransportError(
                "The server answered without a snapshot or a problem.".to_owned(),
            )),
            Posted::Answer(Some(answer)) => answer_of(&answer),
        }
    }
}

// A request that failed, said without its URL: a query can carry a token.
fn transport_error(error: reqwest::Error) -> TransportError {
    TransportError(error.without_url().to_string())
}

fn answer_of(answer: &Value) -> Result<ServerAnswer, TransportError> {
    if let Some(problem) = answer.get("problem").and_then(problem_of) {
        return Ok(ServerAnswer::Refused(problem));
    }
    let snapshot = snapshot_of(answer)?;
    Ok(ServerAnswer::Stored {
        id: answer.get("id").and_then(|i| i.as_str()).map(str::to_owned),
        snapshot,
    })
}

fn snapshot_of(value: &Value) -> Result<ServerSnapshot, TransportError> {
    let state = value
        .get("state")
        .and_then(|s| s.as_str())
        .ok_or_else(|| TransportError("The server answered a snapshot without a state.".to_owned()))?
        .to_owned();
    // A revision the store does not record stays `None`: it is not revision 0, which would order every later answer
    // below it. One that is not an integer from zero a double holds exactly is refused, not rounded: a revision read as
    // larger than it is would make every later snapshot look stale, and no store counts below zero.
    let revision = match value.get("revision") {
        None | Some(Value::Null) => None,
        Some(revision) => Some(revision_of(revision).ok_or_else(|| {
            TransportError(format!(
                "The server answered a revision that is not a whole number from zero: {}.",
                revision.to_json()
            ))
        })?),
    };
    // A context that is null or left out is empty. One that is not an object is not a context any store wrote: the
    // answer that holds it fails, and a push that holds it is dropped.
    let context = match value.get("context") {
        None | Some(Value::Null) => Map::new(),
        Some(Value::Object(context)) if deeper_than_stored(context) => return Err(TransportError(too_deep_message())),
        Some(Value::Object(context)) => without_nulls(context),
        Some(_) => {
            return Err(TransportError(
                "The server answered a context that is not an object.".to_owned(),
            ))
        }
    };
    // A due time is known only when the server says so, `dueAtKnown: true`, and carries it: one it says it cannot
    // know, or does not say it knows, stays unknown, so it is never read as "no timer". A dueAtKnown that is not a
    // boolean, or a dueAt that is neither an instant with its offset nor null, is not one a host wrote.
    let known = match value.get("dueAtKnown") {
        None | Some(Value::Null) => false,
        Some(Value::Bool(known)) => *known,
        Some(other) => {
            return Err(TransportError(format!(
                "The server answered a dueAtKnown that is not a boolean: {}.",
                other.to_json()
            )))
        }
    };
    let due_at = match value.get("dueAt") {
        None => DueAt::Unknown,
        Some(Value::Null) => DueAt::None,
        Some(Value::String(s)) if is_instant(&s.to_string_lossy()) => DueAt::At(s.to_string_lossy()),
        Some(due) => {
            return Err(TransportError(format!(
                "The server answered a dueAt that is not an instant: {}.",
                due.to_json()
            )))
        }
    };
    let due_at = if known { due_at } else { DueAt::Unknown };
    // A host serves rowId as a GraphQL Long: a whole number, or null. Anything else no host wrote, and neither did one
    // past 2^53 - 1, which a double does not tell from its neighbours.
    let row_id = match value.get("rowId") {
        None | Some(Value::Null) => None,
        Some(Value::Number(n)) if n.fract() == 0.0 && n.abs() <= MAX_SAFE_INTEGER => {
            Some(trax_state_machine::number_text(*n))
        }
        Some(row) => {
            return Err(TransportError(format!(
                "The server answered a rowId that is not a whole number: {}.",
                row.to_json()
            )))
        }
    };
    Ok(ServerSnapshot {
        row_id,
        revision,
        state,
        context,
        due_at,
    })
}

// Whether `text` is an instant as client/PROTOCOL.md spells one: a date from year 1, an uppercase `T`, a time to the
// second with any fraction, and its offset (an uppercase `Z`, or `+hh:mm` of at most 14 hours), each field in range.
// A time without its offset names no instant.
fn is_instant(text: &str) -> bool {
    let b = text.as_bytes();
    let digits = |from: usize, len: usize| -> Option<u32> {
        let part = b.get(from..from + len)?;
        part.iter()
            .all(u8::is_ascii_digit)
            .then(|| part.iter().fold(0, |n, d| n * 10 + u32::from(d - b'0')))
    };
    let at = |i: usize, c: u8| b.get(i) == Some(&c);
    let (Some(year), Some(month), Some(day), Some(hour), Some(minute), Some(second)) = (
        digits(0, 4),
        digits(5, 2),
        digits(8, 2),
        digits(11, 2),
        digits(14, 2),
        digits(17, 2),
    ) else {
        return false;
    };
    if !(at(4, b'-') && at(7, b'-') && at(10, b'T') && at(13, b':') && at(16, b':')) {
        return false;
    }
    let leap = year % 4 == 0 && (year % 100 != 0 || year % 400 == 0);
    let days = match month {
        1 | 3 | 5 | 7 | 8 | 10 | 12 => 31,
        4 | 6 | 9 | 11 => 30,
        2 if leap => 29,
        2 => 28,
        _ => return false,
    };
    if year == 0 || day == 0 || day > days || hour > 23 || minute > 59 || second > 59 {
        return false;
    }
    let mut i = 19;
    if at(i, b'.') {
        let fraction = b[i + 1..].iter().take_while(|d| d.is_ascii_digit()).count();
        if fraction == 0 {
            return false;
        }
        i += 1 + fraction;
    }
    if at(i, b'Z') {
        return i + 1 == b.len();
    }
    if !(at(i, b'+') || at(i, b'-')) || !at(i + 3, b':') || i + 6 != b.len() {
        return false;
    }
    matches!((digits(i + 1, 2), digits(i + 4, 2)), (Some(h), Some(m)) if m <= 59 && h * 60 + m <= 14 * 60)
}

// The largest integer a double holds exactly, 2^53 - 1: past it a revision cannot be told from its neighbours.
const MAX_SAFE_INTEGER: f64 = 9_007_199_254_740_991.0;

fn revision_of(value: &Value) -> Option<i64> {
    match value {
        Value::Number(n) if n.fract() == 0.0 && (0.0..=MAX_SAFE_INTEGER).contains(n) => Some(*n as i64),
        _ => None,
    }
}

fn problem_of(value: &Value) -> Option<ServerProblem> {
    let code = value.get("code")?.as_str()?.to_owned();
    let message = value.get("message").and_then(|m| m.as_str()).unwrap_or("").to_owned();
    Some(ServerProblem { code, message })
}

impl MachineServer for GraphQLMachineServer {
    async fn start(&self, input: Option<Value>, request_id: String) -> Result<ServerAnswer, TransportError> {
        self.inner
            .run(
                "start",
                &[("input", input), ("requestId", Some(Value::from(request_id)))],
            )
            .await
    }

    async fn event(&self, request: EventRequest) -> Result<ServerAnswer, TransportError> {
        let field = event_field(&request.trigger);
        // An event is never sent as one of the machine's own operations, whatever its trigger is named.
        if OPERATIONS.contains(&field.as_str()) {
            return Ok(ServerAnswer::Refused(ServerProblem {
                code: codes::NO_TRANSITION.to_owned(),
                message: format!(
                    "'{}' names the operation '{field}', not an event of '{}'.",
                    request.trigger, self.inner.machine
                ),
            }));
        }
        self.inner
            .run(
                &field,
                &[
                    ("id", Some(Value::from(request.id))),
                    ("input", request.input),
                    ("requestId", Some(Value::from(request.request_id))),
                    ("clientResult", request.client_result.map(Value::from)),
                ],
            )
            .await
    }

    async fn get(&self, id: String) -> Result<ServerAnswer, TransportError> {
        match self.inner.post("get", &[("id", Some(Value::from(id)))]).await? {
            Posted::Refused(problem) => Ok(ServerAnswer::Refused(problem)),
            Posted::Answer(None) => Ok(ServerAnswer::Refused(ServerProblem {
                code: codes::NOT_FOUND.to_owned(),
                message: "No instance with that id.".to_owned(),
            })),
            Posted::Answer(Some(answer)) => answer_of(&answer),
        }
    }

    fn subscribe(&self, id: String, sink: StreamSink) -> Box<dyn Subscription> {
        let Some(runtime) = self
            .inner
            .runtime
            .clone()
            .or_else(|| tokio::runtime::Handle::try_current().ok())
        else {
            sink(StreamMessage::Ended {
                reason: StreamEndReason::Failed,
                problem: ServerProblem {
                    code: codes::TRANSPORT_ERROR.to_owned(),
                    message: "The stream was asked for outside a tokio runtime, and the server's options name none."
                        .to_owned(),
                },
            });
            return Box::new(Stream(None));
        };
        let inner = self.inner.clone();
        Box::new(Stream(Some(runtime.spawn(async move { inner.stream(id, sink).await }))))
    }
}

// One wait of the resubscribe schedule: chosen uniformly between half of `step` and all of it, from `random` in [0, 1],
// so the clients a host dropped together do not all subscribe again at the same moment. A draw of 0 waits all of it.
fn jittered(step: Duration, random: f64) -> Duration {
    step.mul_f64(1.0 - 0.5 * random.clamp(0.0, 1.0))
}

static DRAWS: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(0);

// A number uniform in [0, 1): the top 53 bits of a counter hashed with the process's random keys.
fn random_unit() -> f64 {
    use std::hash::{BuildHasher, Hasher};
    let mut hasher = std::collections::hash_map::RandomState::new().build_hasher();
    hasher.write_u64(DRAWS.fetch_add(1, std::sync::atomic::Ordering::Relaxed));
    (hasher.finish() >> 11) as f64 / (1u64 << 53) as f64
}

// The operations a machine serves beside its events. An event's field is never looked up among them.
const OPERATIONS: [&str; 4] = ["start", "get", "discard", "changed"];

// The task that follows one instance; dropping the handle stops it and closes its socket.
struct Stream(Option<JoinHandle<()>>);

impl Subscription for Stream {}

impl Drop for Stream {
    fn drop(&mut self) {
        if let Some(task) = &self.0 {
            task.abort();
        }
    }
}

// How one subscription over one socket ended.
enum Ended {
    // For good: the instance is gone, this client is outdated, or the host refused the socket. Nothing is subscribed
    // again.
    ForGood,
    // Without saying why: subscribed again after the next delay.
    Again,
}

impl Inner {
    // Subscribes, and subscribes again after each delay whenever a stream ends without saying why. Each subscription
    // has a socket of its own, opened when it starts and closed when it ends.
    async fn stream(&self, id: String, sink: StreamSink) {
        let mut attempt = 0usize;
        // Resubscribes since a stream last delivered a change, gone or a reload; past the most attempts, the stream is
        // lost.
        let mut tries = 0usize;
        loop {
            // A provider that panics (a host callback a binding wraps) ends that subscription as one that ended without
            // saying why, so the stream is subscribed again rather than dying silently.
            let once = AssertUnwindSafe(self.subscribe_once(&id, &sink, &mut attempt, &mut tries)).catch_unwind();
            match once.await.unwrap_or(Ended::Again) {
                Ended::ForGood => return,
                Ended::Again if self.max_resubscribe_attempts.is_some_and(|most| tries >= most) => {
                    sink(StreamMessage::Ended {
                        reason: StreamEndReason::Lost,
                        problem: ServerProblem {
                            code: codes::STREAM_LOST.to_owned(),
                            message: format!(
                                "The stream was lost: it could not be subscribed again after {tries} tries."
                            ),
                        },
                    });
                    return;
                }
                Ended::Again => {
                    tries += 1;
                    let step = self.resubscribe_delays[attempt.min(self.resubscribe_delays.len() - 1)];
                    let delay = jittered(step, (self.random)());
                    attempt += 1;
                    tokio::time::sleep(delay).await;
                }
            }
        }
    }

    // Opens a socket and has it acknowledged. `Err(Some)` when the host refused it (a 401 or 403 upgrade, or a close
    // with 4401 or 4403 before the acknowledgement), `Err(None)` when it could not be opened for any other reason.
    async fn connect(&self) -> Result<Socket, Option<ServerProblem>> {
        let Ok(mut request) = self.socket.as_str().into_client_request() else {
            return Err(None);
        };
        if let Some(headers) = &self.headers {
            let Ok(headers) = headers().await else {
                return Err(None);
            };
            request.headers_mut().extend(headers);
        }
        request.headers_mut().insert(
            "Sec-WebSocket-Protocol",
            HeaderValue::from_static("graphql-transport-ws"),
        );
        let config = WebSocketConfig::default()
            .max_message_size(Some(self.max_message_size))
            .max_frame_size(Some(self.max_message_size));
        let mut socket = match tokio_tungstenite::connect_async_with_config(request, Some(config), false).await {
            Ok((socket, _)) => socket,
            Err(tokio_tungstenite::tungstenite::Error::Http(response)) => {
                return Err(refused_upgrade(response.status().as_u16()));
            }
            Err(_) => return Err(None),
        };

        // Asked for on every connection, so a token that expired since the last one is not sent again.
        let mut init = Map::new();
        init.insert("type".into(), Value::from("connection_init"));
        if let Some(params) = &self.connection_params {
            match params().await {
                Ok(Some(payload)) => {
                    init.insert("payload".into(), payload);
                }
                Ok(None) => {}
                Err(_) => {
                    let _ = socket.close(None).await;
                    return Err(None);
                }
            }
        }
        if socket.send(Message::text(Value::Object(init).to_json())).await.is_err() {
            return Err(None);
        }
        // Acknowledged, or closed before: a host that turns the caller away closes here.
        loop {
            match socket.next().await {
                Some(Ok(Message::Text(text))) => match Value::parse(text.as_str()) {
                    Err(_) => {
                        close_not_json(&mut socket).await;
                        return Err(None);
                    }
                    Ok(message) => match message.get("type").and_then(|t| t.as_str()) {
                        Some("connection_ack") => break,
                        Some("ping") => {
                            let _ = socket.send(Message::text(r#"{"type":"pong"}"#)).await;
                        }
                        _ => {}
                    },
                },
                Some(Ok(Message::Ping(_) | Message::Pong(_) | Message::Binary(_) | Message::Frame(_))) => {}
                Some(Ok(Message::Close(frame))) => return Err(refused_close(frame.as_ref())),
                _ => return Err(None),
            }
        }
        Ok(socket)
    }

    async fn subscribe_once(&self, id: &str, sink: &StreamSink, attempt: &mut usize, tries: &mut usize) -> Ended {
        // A host that accepts the connection but never acknowledges it is tried again; one that refused it is not.
        let mut socket = match tokio::time::timeout(self.connect_timeout, self.connect()).await {
            Ok(Ok(socket)) => socket,
            Ok(Err(Some(refusal))) => {
                sink(StreamMessage::Refused(refusal));
                return Ended::ForGood;
            }
            Ok(Err(None)) | Err(_) => return Ended::Again,
        };

        let mut variables = Map::new();
        variables.insert("id".into(), Value::from(id));
        let mut payload = Map::new();
        payload.insert("id".into(), Value::from(self.changed.as_str()));
        payload.insert("variables".into(), Value::Object(variables));
        let mut subscribe = Map::new();
        subscribe.insert("id".into(), Value::from("1"));
        subscribe.insert("type".into(), Value::from("subscribe"));
        subscribe.insert("payload".into(), Value::Object(payload));
        if socket
            .send(Message::text(Value::Object(subscribe).to_json()))
            .await
            .is_err()
        {
            return Ended::Again;
        }

        // A host that says nothing for half the idle limit is pinged; one that says nothing for the rest of it is gone.
        let mut pinged = false;
        // The snapshots this subscription has delivered. Its first is the instance as it is now, which every new stream
        // sends, so only a second one shows the stream lasted: the resubscribe delays start over then, and a host that
        // drops each stream right after its first push is subscribed again later each time.
        let mut pushes = 0usize;
        let ended = loop {
            let next = match tokio::time::timeout(self.idle_timeout / 2, socket.next()).await {
                Ok(next) => {
                    pinged = false;
                    next
                }
                Err(_) if !pinged => {
                    pinged = true;
                    if socket.send(Message::text(r#"{"type":"ping"}"#)).await.is_err() {
                        break Ended::Again;
                    }
                    continue;
                }
                Err(_) => break Ended::Again,
            };
            let text = match next {
                Some(Ok(Message::Text(text))) => text,
                Some(Ok(Message::Ping(_) | Message::Pong(_) | Message::Binary(_) | Message::Frame(_))) => continue,
                Some(Ok(Message::Close(frame))) => match refused_close(frame.as_ref()) {
                    Some(refusal) => {
                        sink(StreamMessage::Refused(refusal));
                        break Ended::ForGood;
                    }
                    None => break Ended::Again,
                },
                _ => break Ended::Again,
            };
            let Ok(message) = Value::parse(text.as_str()) else {
                close_not_json(&mut socket).await;
                return Ended::Again;
            };
            match message.get("type").and_then(|t| t.as_str()) {
                Some("ping") => {
                    let _ = socket.send(Message::text(r#"{"type":"pong"}"#)).await;
                }
                Some("next") => {
                    // A change, gone or a reload delivered: the stream held, so the drops in a row are counted again
                    // from zero. A subscribe going out, or a `next` with only errors, delivers nothing and does not.
                    let delivered = Cell::new(false);
                    let deliver = |message: StreamMessage| {
                        if matches!(
                            message,
                            StreamMessage::Changed(_) | StreamMessage::Reload | StreamMessage::Gone { .. }
                        ) {
                            delivered.set(true);
                        }
                        sink(message);
                    };
                    let ended = self.on_next(message.get("payload"), &deliver, &mut pushes);
                    if delivered.get() {
                        *tries = 0;
                    }
                    if pushes >= 2 {
                        *attempt = 0;
                    }
                    if let Some(ended) = ended {
                        break ended;
                    }
                }
                Some("error") => {
                    let first = message
                        .get("payload")
                        .and_then(|p| p.as_array())
                        .and_then(|e| e.first());
                    let code = first
                        .and_then(|error| error.get("extensions"))
                        .and_then(|x| x.get("code"))
                        .and_then(|c| c.as_str());
                    // The same codes end the stream as in a `next`: CLIENT_OUTDATED, and the refusals.
                    if code == Some(codes::CLIENT_OUTDATED) {
                        sink(StreamMessage::ClientOutdated);
                        break Ended::ForGood;
                    }
                    break match first.and_then(|error| self.refused_by(error)) {
                        Some(refusal) => {
                            sink(StreamMessage::Refused(refusal));
                            Ended::ForGood
                        }
                        None => Ended::Again,
                    };
                }
                Some("complete") => break Ended::Again,
                _ => {}
            }
        };
        let _ = socket.close(None).await;
        ended
    }

    // One event of the stream: a message for the controller, nothing, or the end of this subscription.
    fn on_next(&self, payload: Option<&Value>, sink: &dyn Fn(StreamMessage), pushes: &mut usize) -> Option<Ended> {
        let payload = payload?;
        if let Some(error) = payload.get("errors").and_then(|e| e.as_array()).and_then(|e| e.first()) {
            let code = error
                .get("extensions")
                .and_then(|x| x.get("code"))
                .and_then(|c| c.as_str());
            if code == Some(codes::CLIENT_OUTDATED) {
                sink(StreamMessage::ClientOutdated);
                return Some(Ended::ForGood);
            }
            if let Some(refusal) = self.refused_by(error) {
                sink(StreamMessage::Refused(refusal));
                return Some(Ended::ForGood);
            }
            return Some(Ended::Again);
        }
        // A push no host wrote (no change, not an object, a problem with no code, a gone that is not a boolean, a
        // snapshot that is not one a store wrote) is dropped, and the instance read again: whatever it stood for may
        // have been missed.
        let malformed = || {
            sink(StreamMessage::Reload);
            None
        };
        let Some(change) = payload.get("data").and_then(|d| d.get(&self.push_field)) else {
            return malformed();
        };
        if !matches!(change, Value::Object(_)) {
            return malformed();
        }
        let problem = match change.get("problem") {
            None | Some(Value::Null) => None,
            Some(problem) => match problem_of(problem) {
                Some(problem) => Some(problem),
                None => return malformed(),
            },
        };
        if let Some(problem) = problem {
            if problem.code == codes::CLIENT_OUTDATED {
                sink(StreamMessage::ClientOutdated);
                return Some(Ended::ForGood);
            }
            if problem.code == codes::NOT_FOUND {
                sink(StreamMessage::Gone { not_found: true });
                return Some(Ended::ForGood);
            }
            return Some(Ended::Again);
        }
        match change.get("gone") {
            None | Some(Value::Bool(false)) => {}
            Some(Value::Bool(true)) => {
                sink(StreamMessage::Gone { not_found: false });
                return Some(Ended::ForGood);
            }
            Some(_) => return malformed(),
        }
        // A reload is not a snapshot: it says nothing of whether the stream lasted, so it is not counted.
        if change.get("reload").and_then(|r| r.as_bool()) == Some(true) {
            sink(StreamMessage::Reload);
            return None;
        }
        let Some(snapshot) = snapshot_of(change).ok().filter(|s| s.revision.is_some()) else {
            return malformed();
        };
        *pushes += 1;
        sink(StreamMessage::Changed(snapshot));
        None
    }
}

impl Inner {
    // The refusal a stream error is when the host turned the caller away with it: an authorization code ends the stream
    // as UNAUTHENTICATED or FORBIDDEN, as 4401 and 4403 do, and a code the caller marked terminal ends it with that
    // code. Subscribing again would get the same answer. Any other error is `None`.
    fn refused_by(&self, error: &Value) -> Option<ServerProblem> {
        let code = error
            .get("extensions")
            .and_then(|x| x.get("code"))
            .and_then(|c| c.as_str())?;
        let code = match code {
            AUTH_NOT_AUTHENTICATED => codes::UNAUTHENTICATED,
            TRAX_AUTHORIZATION | AUTH_NOT_AUTHORIZED => codes::FORBIDDEN,
            code if self.terminal_stream_errors.contains(code) => code,
            _ => return None,
        };
        let message = match error.get("message").and_then(|m| m.as_str()).filter(|m| !m.is_empty()) {
            Some(message) => message.to_owned(),
            None => format!("The host refused the stream: {code}."),
        };
        Some(ServerProblem {
            code: code.to_owned(),
            message,
        })
    }
}

// Closes a socket that sent text that is not JSON, which is no graphql-transport-ws message, with the protocol's 4400.
async fn close_not_json(socket: &mut Socket) {
    let frame = CloseFrame {
        code: CloseCode::from(4400),
        reason: "The message is not JSON.".into(),
    };
    let _ = socket.close(Some(frame)).await;
}

// The codes a host refuses a stream's caller with as a GraphQL error: Trax's own, and Hot Chocolate's.
const TRAX_AUTHORIZATION: &str = "TRAX_AUTHORIZATION";
const AUTH_NOT_AUTHORIZED: &str = "AUTH_NOT_AUTHORIZED";
const AUTH_NOT_AUTHENTICATED: &str = "AUTH_NOT_AUTHENTICATED";

// The refusal a close frame is when the host turned the caller away with it: 4401 is `UNAUTHENTICATED`, 4403
// `FORBIDDEN`. Subscribing again would get the same answer. Any other close, or none, is `None`.
fn refused_close(frame: Option<&CloseFrame>) -> Option<ServerProblem> {
    let frame = frame?;
    let close = u16::from(frame.code);
    let code = refusal_code(close, 4401, 4403)?;
    let reason: &str = &frame.reason;
    let message = if reason.is_empty() {
        format!("The host refused the socket: {close}.")
    } else {
        format!("The host refused the socket: {close} {reason}.")
    };
    Some(ServerProblem {
        code: code.to_owned(),
        message,
    })
}

// The refusal an upgrade's status is when the host turned the caller away with it: 401 or 403.
fn refused_upgrade(status: u16) -> Option<ServerProblem> {
    let code = refusal_code(status, 401, 403)?;
    Some(ServerProblem {
        code: code.to_owned(),
        message: format!("The host refused the socket's upgrade: {status}."),
    })
}

fn refusal_code(status: u16, unauthorized: u16, forbidden: u16) -> Option<&'static str> {
    if status == unauthorized {
        Some(codes::UNAUTHENTICATED)
    } else if status == forbidden {
        Some(codes::FORBIDDEN)
    } else {
        None
    }
}

// An endpoint must be over TLS unless it is cleartext to this machine written plainly, or the caller accepts
// cleartext. The error names the scheme and host only, never the path or the query.
fn require_secure(endpoint: &str, secure_scheme: &str, allow_insecure: bool) -> Result<(), ConfigError> {
    let url =
        reqwest::Url::parse(endpoint).map_err(|e| ConfigError(format!("The endpoint is not an absolute URL: {e}.")))?;
    if allow_insecure || url.scheme() == secure_scheme {
        return Ok(());
    }
    let cleartext = if secure_scheme == "https" { "http" } else { "ws" };
    if url.scheme() == cleartext && names_loopback(endpoint, cleartext) {
        return Ok(());
    }
    let host = url.host_str().unwrap_or("");
    let port = url.port().map(|p| format!(":{p}")).unwrap_or_default();
    Err(ConfigError(format!(
        "The endpoint {}://{host}{port} is not over TLS, so whatever authenticates the client would travel in \
         cleartext. Use {secure_scheme}://, a loopback host, or set allow_insecure_transport when the network is \
         trusted.",
        url.scheme()
    )))
}

// Whether `endpoint`, as written, is `<scheme>://` and a loopback host spelled plainly (client/PROTOCOL.md): `localhost`,
// `127.a.b.c` with each octet 0 to 255 and no leading zero, or `[::1]`, then an optional port of up to five digits and
// nothing, a path, a query or a fragment. It reads the text, not the parsed URL, which reads `127.1`, `0x7f.0.0.1`,
// `[0:0:0:0:0:0:0:1]` and `user@localhost` as loopback too: the three clients take the same spellings. The tabs,
// newlines and leading spaces a URL parser drops are dropped first, as the TypeScript clients drop them.
fn names_loopback(endpoint: &str, scheme: &str) -> bool {
    let bare: String = endpoint
        .trim_start_matches(|c: char| c <= ' ')
        .chars()
        .filter(|c| !matches!(c, '\t' | '\n' | '\r'))
        .collect();
    let Some(rest) = bare
        .get(..scheme.len() + 3)
        .filter(|head| head.eq_ignore_ascii_case(&format!("{scheme}://")))
        .map(|_| &bare[scheme.len() + 3..])
    else {
        return false;
    };
    let octet = |o: &str| {
        !o.is_empty()
            && o.len() <= 3
            && o.bytes().all(|b| b.is_ascii_digit())
            && (o == "0" || !o.starts_with('0'))
            && o.parse::<u16>().is_ok_and(|n| n <= 255)
    };
    let host_len = if rest.get(..9).is_some_and(|h| h.eq_ignore_ascii_case("localhost")) {
        9
    } else if let Some(v6) = rest.strip_prefix("[::1]") {
        rest.len() - v6.len()
    } else {
        let end = rest
            .find(|c: char| !(c.is_ascii_digit() || c == '.'))
            .unwrap_or(rest.len());
        let parts: Vec<&str> = rest[..end].split('.').collect();
        if parts.len() == 4 && parts[0] == "127" && parts.iter().all(|p| octet(p)) {
            end
        } else {
            return false;
        }
    };
    let mut after = &rest[host_len..];
    if let Some(port) = after.strip_prefix(':') {
        let digits = port.bytes().take_while(u8::is_ascii_digit).count();
        if digits == 0 || digits > 5 {
            return false;
        }
        after = &port[digits..];
    }
    after.is_empty() || after.starts_with(['/', '?', '#'])
}

/// The variables a document declares (`$id: UUID!` declares `id`).
fn declared_variables(document: &str) -> HashSet<String> {
    let mut names = HashSet::new();
    let mut rest = document;
    while let Some(at) = rest.find('$') {
        rest = &rest[at + 1..];
        let name: String = rest
            .chars()
            .take_while(|c| c.is_ascii_alphanumeric() || *c == '_')
            .collect();
        if !name.is_empty() && rest[name.len()..].trim_start().starts_with(':') {
            names.insert(name);
        }
    }
    names
}

/// The machine's field under `machines`: its kebab-case id in camelCase (`topic-map` is `topicMap`).
pub fn machine_field(id: &str) -> String {
    id.split('-')
        .filter(|p| !p.is_empty())
        .enumerate()
        .map(|(i, p)| {
            if i == 0 {
                p.to_owned()
            } else {
                // By character, not byte, so a part that starts with a character of several bytes is upper-cased whole.
                let mut chars = p.chars();
                chars
                    .next()
                    .map(|c| c.to_uppercase().chain(chars).collect())
                    .unwrap_or_default()
            }
        })
        .collect()
}

/// An event's field: the trigger in camelCase, as the server names it. The leading run of capitals is lowered, keeping
/// the last one of a run a lowercase letter follows (`ID` is `id`, `URLPath` is `urlPath`).
pub fn event_field(trigger: &str) -> String {
    let upper = trigger.chars().take_while(|c| c.is_ascii_uppercase()).count();
    if upper == 0 {
        return trigger.to_owned();
    }
    if upper == 1 || upper == trigger.len() {
        return trigger[..upper].to_lowercase() + &trigger[upper..];
    }
    trigger[..upper - 1].to_lowercase() + &trigger[upper - 1..]
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn fields_are_named_as_the_server_names_them() {
        assert_eq!(machine_field("topic-map"), "topicMap");
        assert_eq!(event_field("CancelBuild"), "cancelBuild");
        assert_eq!(event_field("ID"), "id");
        assert_eq!(event_field("URLPath"), "urlPath");
        assert_eq!(event_field("coin"), "coin");
    }

    #[test]
    fn an_answer_without_a_revision_has_none() {
        let answer = Value::parse(r#"{"id":"i-1","revision":null,"state":"Locked","context":{}}"#).unwrap();
        let ServerAnswer::Stored { snapshot, .. } = answer_of(&answer).unwrap() else {
            panic!("expected a snapshot");
        };
        assert_eq!(snapshot.revision, None);
    }

    #[test]
    fn an_answer_whose_context_is_not_an_object_fails() {
        for context in [r#""x""#, "[]", "5", "true"] {
            let answer = Value::parse(&format!(
                r#"{{"id":"i-1","revision":1,"state":"Locked","context":{context}}}"#
            ))
            .unwrap();

            let Err(error) = answer_of(&answer) else {
                panic!("the context {context} was read");
            };

            assert!(error.0.contains("context"), "{}", error.0);
        }
    }

    #[test]
    fn an_answer_with_a_null_or_no_context_has_an_empty_one() {
        for context in [r#","context":null"#, ""] {
            let answer = Value::parse(&format!(r#"{{"id":"i-1","revision":1,"state":"Locked"{context}}}"#)).unwrap();

            let Ok(ServerAnswer::Stored { snapshot, .. }) = answer_of(&answer) else {
                panic!("the answer {context:?} was not read");
            };

            assert!(snapshot.context.is_empty());
        }
    }

    #[test]
    fn an_answer_whose_context_nests_deeper_than_a_store_writes_fails() {
        // The context's member nests `depth` objects under it; the snapshot and the context count as two levels of 64.
        let read = |depth: usize| {
            let context = format!(r#"{{"a":{}true{}}}"#, r#"{"a":"#.repeat(depth), "}".repeat(depth));
            let answer = Value::parse(&format!(
                r#"{{"id":"i-1","revision":1,"state":"Locked","context":{context}}}"#
            ))
            .unwrap();
            answer_of(&answer).map(|_| ())
        };

        assert_eq!(read(62), Ok(()));
        let Err(error) = read(63) else {
            panic!("a context past the limit was read");
        };
        assert!(error.0.contains("deeper"), "{}", error.0);
    }

    // What `on_next` does with one `next` payload: the messages it delivered, how many pushes it counted, and whether
    // it ended the subscription.
    fn next_of(payload: &str) -> (Vec<StreamMessage>, usize, bool) {
        let server = GraphQLMachineServer::new(options(
            "https://api.example.com/graphql",
            "wss://api.example.com/graphql",
        ))
        .unwrap();
        let delivered = Arc::new(std::sync::Mutex::new(Vec::new()));
        let into = delivered.clone();
        let sink: StreamSink = Arc::new(move |m| into.lock().unwrap().push(m));
        let mut pushes = 0;
        let ended = server
            .inner
            .on_next(Some(&Value::parse(payload).unwrap()), &*sink, &mut pushes)
            .is_some();
        let delivered = delivered.lock().unwrap().clone();
        (delivered, pushes, ended)
    }

    #[test]
    fn a_malformed_push_is_dropped_and_the_instance_read_again() {
        for change in [
            r#"{"state":"Locked","revision":1,"context":"x"}"#,
            r#"{"state":"Locked","revision":1,"context":[]}"#,
            r#"{"state":"Locked","revision":1,"context":5}"#,
            r#"{"state":"Locked","revision":-1,"context":{}}"#,
            r#"{"state":"Locked","revision":1,"context":{},"dueAt":"not a time"}"#,
            r#"{"state":"Locked","revision":1,"context":{},"gone":"yes"}"#,
            r#"{"state":5,"revision":1,"context":{}}"#,
            r#"{"revision":1,"context":{}}"#,
            r#""Locked""#,
            r#"["Locked"]"#,
            "null",
        ] {
            let (delivered, pushes, ended) = next_of(&format!(r#"{{"data":{{"turnstileChanged":{change}}}}}"#));

            assert_eq!(delivered, vec![StreamMessage::Reload], "{change}");
            assert_eq!((pushes, ended), (0, false), "{change}");
        }
        // No change at all, or a problem that is not one: C# and TypeScript read the instance again on these too.
        for payload in [
            r#"{"data":null}"#,
            r#"{"data":{}}"#,
            r#"{}"#,
            r#"{"data":{"turnstileChanged":{"problem":"NOT_FOUND"}}}"#,
            r#"{"data":{"turnstileChanged":{"problem":5}}}"#,
            r#"{"data":{"turnstileChanged":{"problem":{"message":"no code"}}}}"#,
        ] {
            let (delivered, pushes, ended) = next_of(payload);

            assert_eq!(delivered, vec![StreamMessage::Reload], "{payload}");
            assert_eq!((pushes, ended), (0, false), "{payload}");
        }
    }

    #[test]
    fn a_push_with_a_null_problem_is_a_snapshot() {
        let (delivered, pushes, ended) =
            next_of(r#"{"data":{"turnstileChanged":{"state":"Locked","revision":1,"context":{},"problem":null}}}"#);

        assert!(
            matches!(delivered.as_slice(), [StreamMessage::Changed(_)]),
            "{delivered:?}"
        );
        assert_eq!((pushes, ended), (1, false));
    }

    #[test]
    fn a_document_declares_its_variables() {
        let declared =
            declared_variables("mutation Op($id: UUID!, $input: CoinInput!, $requestId: String!) { x(id: $id) }");
        assert_eq!(
            declared,
            ["id", "input", "requestId"].iter().map(|s| s.to_string()).collect()
        );
    }

    fn options(endpoint: &str, socket: &str) -> GraphQLMachineServerOptions {
        GraphQLMachineServerOptions::new(
            endpoint,
            socket,
            "turnstile",
            vec![ManifestDocument {
                id: "changed-1".into(),
                operation: "changed".into(),
                document: "subscription Changed($id: UUID!) { x }".into(),
            }],
        )
    }

    #[test]
    fn a_cleartext_endpoint_on_another_host_is_refused() {
        for (endpoint, socket) in [
            ("http://api.example.com/graphql", "wss://api.example.com/graphql"),
            ("https://api.example.com/graphql", "ws://api.example.com/graphql"),
            ("http://10.0.0.5/graphql", "wss://10.0.0.5/graphql"),
            ("https://[2001:db8::1]/graphql", "ws://[2001:db8::1]/graphql"),
        ] {
            let Err(error) = GraphQLMachineServer::new(options(endpoint, socket)) else {
                panic!("{endpoint} {socket} was accepted");
            };
            assert!(error.0.contains("not over TLS"), "{}", error.0);
        }
    }

    #[test]
    fn the_refusal_names_the_host_but_not_the_query() {
        let Err(error) = GraphQLMachineServer::new(options(
            "http://api.example.com:8080/graphql?access_token=SECRET",
            "wss://api.example.com/graphql",
        )) else {
            panic!("accepted");
        };
        assert!(error.0.contains("http://api.example.com:8080"), "{}", error.0);
        assert!(!error.0.contains("SECRET"), "{}", error.0);
    }

    #[test]
    fn tls_or_a_loopback_host_is_accepted() {
        for (endpoint, socket) in [
            ("https://api.example.com/graphql", "wss://api.example.com/graphql"),
            ("http://localhost:5000/graphql", "ws://localhost:5000/graphql"),
            ("http://127.0.0.1:5000/graphql", "ws://127.0.0.1:5000/graphql"),
            ("http://127.4.5.6/graphql", "ws://127.4.5.6/graphql"),
            ("http://[::1]:5000/graphql", "ws://[::1]:5000/graphql"),
            ("HTTP://LOCALHOST/graphql?x#y", "WS://LocalHost"),
        ] {
            assert!(
                GraphQLMachineServer::new(options(endpoint, socket)).is_ok(),
                "{endpoint} {socket}"
            );
        }
    }

    // The spellings a URL parser reads as loopback and the plain rule does not (client/PROTOCOL.md): each is refused,
    // as the TypeScript clients refuse it, and so is a loopback host after a scheme that is neither http nor ws.
    #[test]
    fn a_loopback_host_written_any_other_way_is_cleartext_to_another_host() {
        for endpoint in [
            "http://127.1/graphql",
            "http://0x7f.0.0.1/graphql",
            "http://127.0.0.01/graphql",
            "http://127.0.0.256/graphql",
            "http://[0:0:0:0:0:0:0:1]/graphql",
            "http://user@localhost/graphql",
            "http://localhost@example.test/graphql",
            "http://localhost./graphql",
            "http://localhost:/graphql",
            "http://localhost:123456/graphql",
            "ftp://localhost/graphql",
        ] {
            assert!(
                GraphQLMachineServer::new(options(endpoint, "wss://api.example.com/graphql")).is_err(),
                "{endpoint}"
            );
        }
        assert!(GraphQLMachineServer::new(options("https://api.example.com/graphql", "ws://127.1/graphql")).is_err());
    }

    #[test]
    fn an_option_no_limit_or_timer_can_honour_is_refused() {
        let refused = |change: fn(&mut GraphQLMachineServerOptions)| {
            let mut given = options("https://api.example.com/graphql", "wss://api.example.com/graphql");
            change(&mut given);
            GraphQLMachineServer::new(given).err()
        };

        for change in [
            (|o| o.request_timeout = Duration::ZERO) as fn(&mut GraphQLMachineServerOptions),
            |o| o.connect_timeout = Duration::ZERO,
            |o| o.idle_timeout = Duration::ZERO,
            |o| o.max_message_size = 0,
            |o| o.resubscribe_delays = Some(vec![Duration::from_millis(10), MAX_DELAY + Duration::from_millis(1)]),
            |o| o.resubscribe_delays = Some(vec![Duration::MAX]),
            |o| o.request_timeout = MAX_DELAY + Duration::from_millis(1),
            |o| o.connect_timeout = MAX_DELAY + Duration::from_millis(1),
            |o| o.idle_timeout = Duration::MAX,
        ] {
            assert!(refused(change).is_some());
        }
        for change in [
            (|o| o.request_timeout = Duration::from_millis(1)) as fn(&mut GraphQLMachineServerOptions),
            |o| o.connect_timeout = Duration::from_millis(1),
            |o| o.idle_timeout = Duration::from_millis(1),
            |o| o.max_message_size = 1,
            |o| o.resubscribe_delays = Some(vec![Duration::ZERO, MAX_DELAY]),
            |o| o.resubscribe_delays = Some(Vec::new()),
            |o| o.request_timeout = MAX_DELAY,
            |o| o.connect_timeout = MAX_DELAY,
            |o| o.idle_timeout = MAX_DELAY,
        ] {
            assert_eq!(refused(change), None);
        }
    }

    #[test]
    fn the_caller_may_accept_cleartext_explicitly() {
        let mut given = options("http://api.example.com/graphql", "ws://api.example.com/graphql");
        given.allow_insecure_transport = true;
        assert!(GraphQLMachineServer::new(given).is_ok());
    }

    #[tokio::test]
    async fn a_failed_request_never_says_its_url() {
        let mut given = options(
            "http://127.0.0.1:9/graphql?access_token=SECRET123",
            "ws://127.0.0.1:9/graphql",
        );
        given.documents.push(ManifestDocument {
            id: "get-1".into(),
            operation: "get".into(),
            document: "query Get($id: UUID!) { x }".into(),
        });
        let server = GraphQLMachineServer::new(given).unwrap();

        let Err(error) = server.get("i-1".into()).await else {
            panic!("nothing listens on port 9");
        };

        assert!(!error.0.contains("SECRET123"), "{}", error.0);
        assert!(!error.0.contains("127.0.0.1"), "{}", error.0);
    }

    // A loopback HTTP host that answers every request with `answer` and counts the requests it received.
    async fn http_host(answer: String) -> (u16, Arc<std::sync::atomic::AtomicUsize>) {
        use std::sync::atomic::Ordering;
        use tokio::io::{AsyncReadExt, AsyncWriteExt};

        let listener = tokio::net::TcpListener::bind("127.0.0.1:0").await.unwrap();
        let port = listener.local_addr().unwrap().port();
        let received = Arc::new(std::sync::atomic::AtomicUsize::new(0));
        let counted = received.clone();
        tokio::spawn(async move {
            loop {
                let Ok((mut tcp, _)) = listener.accept().await else {
                    return;
                };
                let counted = counted.clone();
                let answer = answer.clone();
                tokio::spawn(async move {
                    let mut read = Vec::new();
                    let mut buffer = [0u8; 4096];
                    let head = loop {
                        if let Some(at) = read.windows(4).position(|w| w == b"\r\n\r\n") {
                            break at;
                        }
                        match tcp.read(&mut buffer).await {
                            Ok(0) | Err(_) => return,
                            Ok(n) => read.extend_from_slice(&buffer[..n]),
                        }
                    };
                    let length = String::from_utf8_lossy(&read[..head])
                        .lines()
                        .filter_map(|line| line.split_once(':'))
                        .find(|(name, _)| name.trim().eq_ignore_ascii_case("content-length"))
                        .and_then(|(_, value)| value.trim().parse::<usize>().ok())
                        .unwrap_or(0);
                    while read.len() < head + 4 + length {
                        match tcp.read(&mut buffer).await {
                            Ok(0) | Err(_) => return,
                            Ok(n) => read.extend_from_slice(&buffer[..n]),
                        }
                    }
                    counted.fetch_add(1, Ordering::SeqCst);
                    let _ = tcp.write_all(answer.as_bytes()).await;
                    let _ = tcp.shutdown().await;
                });
            }
        });
        (port, received)
    }

    fn json_answer(body: &str) -> String {
        format!(
            "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{body}",
            body.len()
        )
    }

    fn redirect_to(port: u16) -> String {
        format!(
            "HTTP/1.1 307 Temporary Redirect\r\nLocation: http://127.0.0.1:{port}/graphql\r\nContent-Length: 0\r\n\
             Connection: close\r\n\r\n"
        )
    }

    fn at(endpoint: String) -> GraphQLMachineServerOptions {
        with_get(options(&endpoint, "ws://127.0.0.1:9/graphql"))
    }

    const NOT_FOUND: &str =
        r#"{"data":{"machines":{"turnstile":{"get":{"problem":{"code":"NOT_FOUND","message":"m"}}}}}}"#;

    #[tokio::test]
    async fn a_redirect_is_not_followed_and_the_other_host_receives_nothing() {
        use std::sync::atomic::Ordering;

        let (other, other_received) = http_host(json_answer(NOT_FOUND)).await;
        let (endpoint, endpoint_received) = http_host(redirect_to(other)).await;
        let server = GraphQLMachineServer::new(at(format!("http://127.0.0.1:{endpoint}/graphql"))).unwrap();

        let Err(error) = server.get("i-1".into()).await else {
            panic!("the redirect was answered");
        };

        assert!(error.0.contains("redirect"), "{}", error.0);
        assert_eq!(endpoint_received.load(Ordering::SeqCst), 1);
        assert_eq!(other_received.load(Ordering::SeqCst), 0);
    }

    #[tokio::test]
    async fn a_builder_of_the_callers_that_follows_redirects_follows_none() {
        use std::sync::atomic::Ordering;

        let (other, other_received) = http_host(json_answer(NOT_FOUND)).await;
        let (endpoint, _) = http_host(redirect_to(other)).await;
        let mut given = at(format!("http://127.0.0.1:{endpoint}/graphql"));
        given.http = Some(reqwest::Client::builder().redirect(reqwest::redirect::Policy::limited(10)));
        let server = GraphQLMachineServer::new(given).unwrap();

        let Err(error) = server.get("i-1".into()).await else {
            panic!("the redirect was answered");
        };

        assert!(error.0.contains("redirect"), "{}", error.0);
        assert_eq!(other_received.load(Ordering::SeqCst), 0);
    }

    #[tokio::test]
    async fn an_answer_from_the_endpoint_itself_is_read() {
        let (endpoint, _) = http_host(json_answer(NOT_FOUND)).await;
        let server = GraphQLMachineServer::new(at(format!("http://127.0.0.1:{endpoint}/graphql"))).unwrap();

        let answer = server.get("i-1".into()).await.unwrap();

        assert!(matches!(answer, ServerAnswer::Refused(ServerProblem { code, .. }) if code == "NOT_FOUND"));
    }

    #[tokio::test]
    async fn an_event_named_as_an_operation_is_refused_and_sends_nothing() {
        use std::sync::atomic::Ordering;

        let (port, received) = http_host(json_answer(NOT_FOUND)).await;
        let mut given = at(format!("http://127.0.0.1:{port}/graphql"));
        for operation in ["start", "discard"] {
            given.documents.push(ManifestDocument {
                id: format!("{operation}-1"),
                operation: operation.into(),
                document: "mutation Op($id: UUID!, $requestId: String!) { x }".into(),
            });
        }
        let server = GraphQLMachineServer::new(given).unwrap();

        for trigger in ["Discard", "Start", "Get", "Changed", "discard"] {
            let answer = server
                .event(EventRequest {
                    id: "i-1".into(),
                    trigger: trigger.into(),
                    input: None,
                    request_id: "r1".into(),
                    client_result: None,
                })
                .await;

            assert!(
                matches!(&answer, Ok(ServerAnswer::Refused(p)) if p.code == codes::NO_TRANSITION),
                "{trigger}: {answer:?}"
            );
        }
        assert_eq!(received.load(Ordering::SeqCst), 0);
    }

    #[test]
    fn a_machine_id_whose_part_starts_with_a_character_of_several_bytes_is_named_without_a_panic() {
        assert_eq!(machine_field("topic-\u{e9}t\u{e9}"), "topic\u{c9}t\u{e9}");
        assert_eq!(machine_field("a-\u{1f600}x"), "a\u{1f600}x");
        assert_eq!(machine_field("map-2d"), "map2d");
    }

    // How the host answers one connection's connection_init.
    #[derive(Clone, Copy)]
    enum Reply {
        // Closes it with 4403, as a host refuses an expired token.
        Refuse,
        // Closes it with 1011, as a host that goes away does.
        Drop,
        // Answers the upgrade 403, before any connection_init.
        RejectUpgrade,
        Acknowledge,
        // Says nothing and holds the connection open.
        Silent,
        // Answers the connection_init with text that is not JSON, and reports the code the client closes with as the
        // connection's token (`closed 4400`).
        NotJson,
        // Acknowledges it, then sends a 64 KiB message.
        Flood,
        // Acknowledges it, then answers every ping with a pong and says nothing else.
        Pong,
        // Acknowledges it, then answers the subscription with a `next` whose first error has this code.
        NextError(&'static str),
        // Acknowledges it, then answers the subscription with an `error` whose first error has this code.
        ErrorMessage(&'static str),
        // Acknowledges it, then answers the subscription with one snapshot and completes it, as a host that drops every
        // stream right after its first push.
        PushThenComplete,
        // Acknowledges it, then answers the subscription with one snapshot and a reload and completes it.
        PushReloadThenComplete,
        // Acknowledges it, then answers the subscription with two snapshots and completes it.
        TwoPushesThenComplete,
    }

    // How the host answers connection n.
    type Replies = fn(usize) -> Reply;

    type Heard = tokio::sync::mpsc::UnboundedReceiver<(Option<String>, Option<String>)>;

    // A host on a loopback port that records each connection's authorization header and connection_init payload and
    // answers connection n (from 0) as `reply(n)` says.
    async fn recording_host(reply: fn(usize) -> Reply) -> (u16, Heard) {
        use tokio_tungstenite::tungstenite::handshake::server::{ErrorResponse, Request, Response};
        use tokio_tungstenite::tungstenite::http::StatusCode;
        use tokio_tungstenite::tungstenite::protocol::frame::coding::CloseCode;
        use tokio_tungstenite::tungstenite::protocol::CloseFrame;

        let listener = tokio::net::TcpListener::bind("127.0.0.1:0").await.unwrap();
        let port = listener.local_addr().unwrap().port();
        let (seen, heard) = tokio::sync::mpsc::unbounded_channel();
        tokio::spawn(async move {
            for n in 0.. {
                let (tcp, _) = listener.accept().await.unwrap();
                let seen = seen.clone();
                let reply = reply(n);
                tokio::spawn(async move {
                    let mut authorization = None;
                    let accepted =
                        tokio_tungstenite::accept_hdr_async(tcp, |request: &Request, mut response: Response| {
                            authorization = request
                                .headers()
                                .get("authorization")
                                .map(|v| v.to_str().unwrap().to_owned());
                            if let Reply::RejectUpgrade = reply {
                                let mut rejected = ErrorResponse::new(Some("Forbidden".to_owned()));
                                *rejected.status_mut() = StatusCode::FORBIDDEN;
                                return Err(rejected);
                            }
                            response.headers_mut().insert(
                                "Sec-WebSocket-Protocol",
                                HeaderValue::from_static("graphql-transport-ws"),
                            );
                            Ok(response)
                        })
                        .await;
                    let Ok(mut socket) = accepted else {
                        let _ = seen.send((authorization, None));
                        return;
                    };
                    let Some(Ok(Message::Text(init))) = socket.next().await else {
                        return;
                    };
                    let token = Value::parse(init.as_str())
                        .unwrap()
                        .get("payload")
                        .and_then(|p| p.get("token"))
                        .and_then(|t| t.as_str())
                        .map(str::to_owned);
                    if let Reply::NotJson = reply {
                        let _ = socket.send(Message::text("<html>not json</html>")).await;
                        let closed = match socket.next().await {
                            Some(Ok(Message::Close(Some(frame)))) => format!("closed {}", u16::from(frame.code)),
                            other => format!("not closed: {other:?}"),
                        };
                        let _ = seen.send((authorization, Some(closed)));
                        return;
                    }
                    let _ = seen.send((authorization, token));
                    match reply {
                        Reply::RejectUpgrade => unreachable!("the upgrade was answered 403"),
                        Reply::NotJson => unreachable!("answered above"),
                        Reply::Drop => {
                            let _ = socket
                                .close(Some(CloseFrame {
                                    code: CloseCode::Error,
                                    reason: "Going away".into(),
                                }))
                                .await;
                            return;
                        }
                        Reply::Acknowledge => {
                            let _ = socket.send(Message::text(r#"{"type":"connection_ack"}"#)).await;
                        }
                        Reply::Silent => {}
                        Reply::NextError(code) | Reply::ErrorMessage(code) => {
                            let _ = socket.send(Message::text(r#"{"type":"connection_ack"}"#)).await;
                            let _ = socket.next().await;
                            let error = format!(r#"[{{"message":"Refused.","extensions":{{"code":"{code}"}}}}]"#);
                            let message = if let Reply::NextError(_) = reply {
                                format!(r#"{{"id":"1","type":"next","payload":{{"errors":{error}}}}}"#)
                            } else {
                                format!(r#"{{"id":"1","type":"error","payload":{error}}}"#)
                            };
                            let _ = socket.send(Message::text(message)).await;
                        }
                        Reply::PushThenComplete | Reply::PushReloadThenComplete | Reply::TwoPushesThenComplete => {
                            let _ = socket.send(Message::text(r#"{"type":"connection_ack"}"#)).await;
                            let _ = socket.next().await;
                            let push = r#"{"id":"1","type":"next","payload":{"data":{"turnstileChanged":{"state":"Locked","revision":1,"context":{}}}}}"#;
                            let _ = socket.send(Message::text(push)).await;
                            let then = match reply {
                                Reply::PushReloadThenComplete => Some(
                                    r#"{"id":"1","type":"next","payload":{"data":{"turnstileChanged":{"reload":true}}}}"#,
                                ),
                                Reply::TwoPushesThenComplete => Some(push),
                                _ => None,
                            };
                            if let Some(then) = then {
                                let _ = socket.send(Message::text(then)).await;
                            }
                            let _ = socket.send(Message::text(r#"{"id":"1","type":"complete"}"#)).await;
                        }
                        Reply::Pong => {
                            let _ = socket.send(Message::text(r#"{"type":"connection_ack"}"#)).await;
                            while let Some(Ok(message)) = socket.next().await {
                                if let Message::Text(text) = message {
                                    if text.as_str().contains(r#""type":"ping""#) {
                                        let _ = socket.send(Message::text(r#"{"type":"pong"}"#)).await;
                                    }
                                }
                            }
                            return;
                        }
                        Reply::Flood => {
                            let _ = socket.send(Message::text(r#"{"type":"connection_ack"}"#)).await;
                            let large = format!(r#"{{"type":"ping","payload":"{}"}}"#, "x".repeat(64 * 1024));
                            let _ = socket.send(Message::text(large)).await;
                        }
                        Reply::Refuse => {
                            let _ = socket
                                .close(Some(CloseFrame {
                                    code: CloseCode::Library(4403),
                                    reason: "Forbidden".into(),
                                }))
                                .await;
                            return;
                        }
                    }
                    while let Some(Ok(_)) = socket.next().await {}
                });
            }
        });
        (port, heard)
    }

    #[tokio::test]
    async fn a_provider_that_panics_fails_that_connection_and_the_stream_is_subscribed_again() {
        use std::sync::atomic::{AtomicU32, Ordering};

        let (port, mut heard) = recording_host(|_| Reply::Acknowledge).await;
        let mut given = options(
            &format!("http://127.0.0.1:{port}/graphql"),
            &format!("ws://127.0.0.1:{port}/graphql"),
        );
        let asked = Arc::new(AtomicU32::new(0));
        given.connection_params = Some(Arc::new(move || {
            let n = asked.fetch_add(1, Ordering::SeqCst) + 1;
            if n == 1 {
                panic!("a host callback's bug");
            }
            Box::pin(async move {
                let mut payload = Map::new();
                payload.insert("token".into(), Value::from(format!("t{n}")));
                Ok(Some(Value::Object(payload)))
            })
        }));
        given.resubscribe_delays = Some(vec![Duration::from_millis(10)]);
        let server = GraphQLMachineServer::new(given).unwrap();

        let _stream = server.subscribe("i-1".into(), Arc::new(|_| {}));
        let heard = tokio::time::timeout(Duration::from_secs(10), heard.recv()).await;

        assert_eq!(
            heard.expect("the stream died with the provider").unwrap(),
            (None, Some("t2".into()))
        );
    }

    #[tokio::test]
    async fn a_headers_provider_that_panics_fails_the_request() {
        let mut given = with_get(options("http://127.0.0.1:9/graphql", "ws://127.0.0.1:9/graphql"));
        given.headers = Some(Arc::new(|| Box::pin(async { panic!("a host callback's bug") })));
        let server = GraphQLMachineServer::new(given).unwrap();

        let answered = tokio::spawn(async move { server.get("i-1".into()).await }).await;

        assert!(matches!(answered, Ok(Err(_))), "{answered:?}");
    }

    #[tokio::test]
    async fn a_stream_dropped_after_its_first_push_backs_off_further_each_time() {
        let (port, mut heard) = recording_host(|_| Reply::PushThenComplete).await;
        let mut given = options(
            &format!("http://127.0.0.1:{port}/graphql"),
            &format!("ws://127.0.0.1:{port}/graphql"),
        );
        given.resubscribe_delays = Some(vec![Duration::from_millis(10), Duration::from_millis(400)]);
        let server = GraphQLMachineServer::new(given).unwrap().with_random(|| 0.0);

        let (deliver, mut delivered) = tokio::sync::mpsc::unbounded_channel();
        let _stream = server.subscribe(
            "i-1".into(),
            Arc::new(move |message| {
                let _ = deliver.send(message);
            }),
        );
        let wait = Duration::from_secs(10);
        tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        let second = std::time::Instant::now();
        tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();

        // Every new stream's first push is the instance as it is, so it says nothing of whether the stream will last.
        assert!(
            second.elapsed() >= Duration::from_millis(300),
            "subscribed again after {:?}",
            second.elapsed()
        );
        assert!(matches!(delivered.try_recv(), Ok(StreamMessage::Changed(_))));
    }

    // Follows "i-1" on a host that answers every connection as `reply` says, with resubscribe delays of 10 ms and
    // `then`, each delay's jitter drawn from `random`, and answers how long after the second connection the third came.
    // These run over a real socket, which a paused clock cannot: tokio jumps a paused clock to the next timer whenever
    // the runtime waits on I/O, so the socket's own timeouts would fire at once. A bound above is therefore never
    // tighter than the next step the delays would take without what the test checks.
    async fn third_connection_after(reply: Replies, then: Duration, random: fn() -> f64) -> Duration {
        let (port, mut heard) = recording_host(reply).await;
        let mut given = options(
            &format!("http://127.0.0.1:{port}/graphql"),
            &format!("ws://127.0.0.1:{port}/graphql"),
        );
        given.resubscribe_delays = Some(vec![Duration::from_millis(10), then]);
        let server = GraphQLMachineServer::new(given).unwrap().with_random(random);

        let _stream = server.subscribe("i-1".into(), Arc::new(|_| {}));
        let wait = Duration::from_secs(10);
        tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        let second = std::time::Instant::now();
        tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        second.elapsed()
    }

    #[tokio::test]
    async fn a_reload_does_not_count_as_a_push_toward_starting_the_delays_over() {
        let after = third_connection_after(|_| Reply::PushReloadThenComplete, Duration::from_millis(400), || 0.0).await;

        assert!(after >= Duration::from_millis(300), "subscribed again after {after:?}");
    }

    #[tokio::test]
    async fn a_stream_that_delivered_a_second_snapshot_starts_the_delays_over() {
        // Started over, the third connection comes after 10 ms; not, after a minute.
        let after = third_connection_after(|_| Reply::TwoPushesThenComplete, Duration::from_secs(60), || 0.0).await;

        assert!(after < Duration::from_secs(30), "subscribed again after {after:?}");
    }

    #[tokio::test]
    async fn a_resubscribe_delay_is_drawn_between_half_its_step_and_all_of_it() {
        // A draw of 1 waits half the step, 1 s; a delay that ignored the draw would wait the whole step, 2 s.
        let after = third_connection_after(|_| Reply::PushThenComplete, Duration::from_millis(2000), || 1.0).await;

        assert!(
            after >= Duration::from_millis(950) && after < Duration::from_millis(2000),
            "subscribed again after {after:?}"
        );
    }

    #[test]
    fn the_jitter_spans_half_the_step_to_all_of_it() {
        let step = Duration::from_millis(400);
        assert_eq!(jittered(step, 0.0), step);
        assert_eq!(jittered(step, 0.5), Duration::from_millis(300));
        assert_eq!(jittered(step, 1.0), Duration::from_millis(200));
        assert_eq!(jittered(step, 7.0), Duration::from_millis(200));

        let draws: Vec<f64> = (0..200).map(|_| random_unit()).collect();
        assert!(draws.iter().all(|d| (0.0..1.0).contains(d)), "{draws:?}");
        assert!(
            draws.iter().any(|d| *d < 0.5) && draws.iter().any(|d| *d >= 0.5),
            "{draws:?}"
        );
    }

    #[test]
    fn only_a_snapshot_counts_as_a_push() {
        let (delivered, pushes, _) = next_of(r#"{"data":{"turnstileChanged":{"reload":true}}}"#);
        assert_eq!((delivered, pushes), (vec![StreamMessage::Reload], 0));

        let (delivered, pushes, _) =
            next_of(r#"{"data":{"turnstileChanged":{"state":"Locked","revision":1,"context":{}}}}"#);
        assert!(matches!(&delivered[..], [StreamMessage::Changed(_)]), "{delivered:?}");
        assert_eq!(pushes, 1);
    }

    #[tokio::test]
    async fn every_connection_asks_for_its_headers_and_params_again() {
        use std::sync::atomic::{AtomicU32, Ordering};

        let (port, mut heard) = recording_host(|n| if n == 0 { Reply::Drop } else { Reply::Acknowledge }).await;
        let mut given = options(
            &format!("http://127.0.0.1:{port}/graphql"),
            &format!("ws://127.0.0.1:{port}/graphql"),
        );
        let headers_asked = Arc::new(AtomicU32::new(0));
        let params_asked = Arc::new(AtomicU32::new(0));
        let asked = headers_asked.clone();
        given.headers = Some(Arc::new(move || {
            let n = asked.fetch_add(1, Ordering::SeqCst) + 1;
            Box::pin(async move {
                let mut headers = HeaderMap::new();
                headers.insert("authorization", HeaderValue::from_str(&format!("Bearer {n}")).unwrap());
                Ok(headers)
            })
        }));
        let asked = params_asked.clone();
        given.connection_params = Some(Arc::new(move || {
            let n = asked.fetch_add(1, Ordering::SeqCst) + 1;
            Box::pin(async move {
                let mut payload = Map::new();
                payload.insert("token".into(), Value::from(format!("t{n}")));
                Ok(Some(Value::Object(payload)))
            })
        }));
        given.resubscribe_delays = Some(vec![Duration::from_millis(10)]);
        let server = GraphQLMachineServer::new(given).unwrap();

        let _stream = server.subscribe("i-1".into(), Arc::new(|_| {}));
        let wait = Duration::from_secs(10);
        let first = tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        let second = tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();

        assert_eq!(first, (Some("Bearer 1".into()), Some("t1".into())));
        assert_eq!(second, (Some("Bearer 2".into()), Some("t2".into())));
    }

    // Follows "i-1" on a host that answers each connection as `reply` says, and hands back what the stream delivers.
    async fn follow_refused(
        reply: fn(usize) -> Reply,
    ) -> (
        Heard,
        tokio::sync::mpsc::UnboundedReceiver<StreamMessage>,
        Box<dyn Subscription>,
    ) {
        let (port, heard) = recording_host(reply).await;
        let mut given = options(
            &format!("http://127.0.0.1:{port}/graphql"),
            &format!("ws://127.0.0.1:{port}/graphql"),
        );
        given.resubscribe_delays = Some(vec![Duration::from_millis(10)]);
        let server = GraphQLMachineServer::new(given).unwrap();
        let (deliver, delivered) = tokio::sync::mpsc::unbounded_channel();
        let stream = server.subscribe(
            "i-1".into(),
            Arc::new(move |message| {
                let _ = deliver.send(message);
            }),
        );
        (heard, delivered, stream)
    }

    #[tokio::test]
    async fn a_socket_the_host_closes_with_4403_ends_the_stream_for_good() {
        let (mut heard, mut delivered, _stream) = follow_refused(|_| Reply::Refuse).await;
        let wait = Duration::from_secs(10);

        tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        let message = tokio::time::timeout(wait, delivered.recv()).await.unwrap().unwrap();
        let again = tokio::time::timeout(Duration::from_millis(200), heard.recv()).await;

        assert_eq!(
            message,
            StreamMessage::Refused(ServerProblem {
                code: "FORBIDDEN".into(),
                message: "The host refused the socket: 4403 Forbidden.".into(),
            })
        );
        assert!(again.is_err(), "the refused socket was opened again");
        assert_eq!(message.end_reason(), Some(StreamEndReason::Refused));
    }

    #[tokio::test]
    async fn an_upgrade_the_host_answers_403_ends_the_stream_for_good() {
        let (mut heard, mut delivered, _stream) = follow_refused(|_| Reply::RejectUpgrade).await;
        let wait = Duration::from_secs(10);

        tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        let message = tokio::time::timeout(wait, delivered.recv()).await.unwrap().unwrap();
        let again = tokio::time::timeout(Duration::from_millis(200), heard.recv()).await;

        assert_eq!(
            message,
            StreamMessage::Refused(ServerProblem {
                code: "FORBIDDEN".into(),
                message: "The host refused the socket's upgrade: 403.".into(),
            })
        );
        assert!(again.is_err(), "the refused socket was opened again");
        assert_eq!(message.end_reason(), Some(StreamEndReason::Refused));
    }

    // Follows "i-1" on a host that answers each connection as `reply` says, with at most `most` resubscribes in a row.
    async fn follow_at_most(
        reply: fn(usize) -> Reply,
        most: Option<usize>,
    ) -> (
        Heard,
        tokio::sync::mpsc::UnboundedReceiver<StreamMessage>,
        Box<dyn Subscription>,
    ) {
        let (port, heard) = recording_host(reply).await;
        let mut given = options(
            &format!("http://127.0.0.1:{port}/graphql"),
            &format!("ws://127.0.0.1:{port}/graphql"),
        );
        given.resubscribe_delays = Some(vec![Duration::from_millis(10)]);
        given.max_resubscribe_attempts = most;
        let server = GraphQLMachineServer::new(given).unwrap();
        let (deliver, delivered) = tokio::sync::mpsc::unbounded_channel();
        let stream = server.subscribe(
            "i-1".into(),
            Arc::new(move |message| {
                let _ = deliver.send(message);
            }),
        );
        (heard, delivered, stream)
    }

    fn lost_after(tries: usize) -> StreamMessage {
        StreamMessage::Ended {
            reason: StreamEndReason::Lost,
            problem: ServerProblem {
                code: "STREAM_LOST".into(),
                message: format!("The stream was lost: it could not be subscribed again after {tries} tries."),
            },
        }
    }

    #[tokio::test]
    async fn a_socket_that_keeps_dropping_ends_the_stream_as_lost_after_the_most_attempts() {
        let (mut heard, mut delivered, _stream) =
            follow_at_most(|_| Reply::Drop, Some(DEFAULT_MAX_RESUBSCRIBE_ATTEMPTS)).await;
        let wait = Duration::from_secs(10);

        // The first connection, then one per attempt.
        for _ in 0..=DEFAULT_MAX_RESUBSCRIBE_ATTEMPTS {
            tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        }
        let message = tokio::time::timeout(wait, delivered.recv()).await.unwrap().unwrap();
        let again = tokio::time::timeout(Duration::from_millis(200), heard.recv()).await;

        assert_eq!(message, lost_after(DEFAULT_MAX_RESUBSCRIBE_ATTEMPTS));
        assert_eq!(message.end_reason(), Some(StreamEndReason::Lost));
        assert!(again.is_err(), "the lost stream was subscribed again");
    }

    #[tokio::test]
    async fn a_stream_that_delivers_counts_the_attempts_again_from_zero() {
        let (mut heard, mut delivered, _stream) =
            follow_at_most(|n| if n == 1 { Reply::PushThenComplete } else { Reply::Drop }, Some(1)).await;
        let wait = Duration::from_secs(10);

        // The first connection, dropped; the second, which starts and completes; the third, dropped: the one attempt
        // since the second started, after which the stream is lost. Without the count starting over, the second would
        // have been the last.
        for _ in 0..3 {
            tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        }
        let mut messages = Vec::new();
        while let Ok(Some(message)) = tokio::time::timeout(wait, delivered.recv()).await {
            let end = message.end_reason().is_some();
            messages.push(message);
            if end {
                break;
            }
        }
        let again = tokio::time::timeout(Duration::from_millis(200), heard.recv()).await;

        assert!(matches!(messages[0], StreamMessage::Changed(_)));
        assert_eq!(messages[1..], [lost_after(1)]);
        assert!(again.is_err(), "the lost stream was subscribed again");
    }

    #[tokio::test]
    async fn a_subscription_that_starts_and_ends_before_it_delivers_does_not_count_the_attempts_again() {
        // Each connection is acknowledged and its subscribe taken, then the stream ends with errors only: nothing was
        // delivered, so the count goes on and the second end is past the one attempt.
        let (mut heard, mut delivered, _stream) = follow_at_most(
            |n| {
                if n == 0 {
                    Reply::NextError("UNAVAILABLE")
                } else {
                    Reply::ErrorMessage("UNAVAILABLE")
                }
            },
            Some(1),
        )
        .await;
        let wait = Duration::from_secs(10);

        for _ in 0..2 {
            tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        }
        let message = tokio::time::timeout(wait, delivered.recv()).await.unwrap().unwrap();
        let again = tokio::time::timeout(Duration::from_millis(200), heard.recv()).await;

        assert_eq!(message, lost_after(1));
        assert!(again.is_err(), "the lost stream was subscribed again");
    }

    #[tokio::test]
    async fn no_most_attempts_subscribes_again_for_as_long_as_the_stream_is_followed() {
        let (mut heard, mut delivered, _stream) = follow_at_most(|_| Reply::Drop, None).await;
        let wait = Duration::from_secs(10);

        for _ in 0..12 {
            tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        }

        assert!(delivered.try_recv().is_err(), "a stream with no most attempts ended");
    }

    #[test]
    fn each_message_that_ends_a_stream_says_why() {
        let problem = ServerProblem {
            code: "FORBIDDEN".into(),
            message: "No.".into(),
        };
        assert_eq!(StreamMessage::Reload.end_reason(), None);
        assert_eq!(
            StreamMessage::Gone { not_found: true }.end_reason(),
            Some(StreamEndReason::Completed)
        );
        assert_eq!(
            StreamMessage::ClientOutdated.end_reason(),
            Some(StreamEndReason::Refused)
        );
        assert_eq!(
            StreamMessage::Refused(problem.clone()).end_reason(),
            Some(StreamEndReason::Refused)
        );
        assert_eq!(
            StreamMessage::Ended {
                reason: StreamEndReason::Failed,
                problem
            }
            .end_reason(),
            Some(StreamEndReason::Failed)
        );
    }

    #[tokio::test]
    async fn a_socket_the_host_closes_with_another_code_is_opened_again() {
        let (mut heard, mut delivered, _stream) =
            follow_refused(|n| if n == 0 { Reply::Drop } else { Reply::Silent }).await;
        let wait = Duration::from_secs(10);

        tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        let again = tokio::time::timeout(wait, heard.recv()).await;

        assert!(again.is_ok(), "the dropped socket was never opened again");
        assert!(delivered.try_recv().is_err(), "a dropped socket delivered a message");
    }

    #[tokio::test]
    async fn a_socket_that_sends_text_that_is_not_json_before_its_ack_is_closed_4400_and_opened_again() {
        let (mut heard, mut delivered, _stream) =
            follow_refused(|n| if n == 0 { Reply::NotJson } else { Reply::Silent }).await;
        let wait = Duration::from_secs(10);

        let (_, closed) = tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        let again = tokio::time::timeout(wait, heard.recv()).await;

        assert_eq!(closed.as_deref(), Some("closed 4400"));
        assert!(again.is_ok(), "the socket was never opened again");
        assert!(delivered.try_recv().is_err(), "the socket delivered a message");
    }

    // The kit's defaults.json, which these hold the private parts of the client to.
    fn kit_defaults() -> Value {
        let file = std::path::PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../../conformance/client/defaults.json");
        Value::parse(&std::fs::read_to_string(&file).unwrap()).unwrap()
    }

    #[test]
    fn the_jitter_bounds_are_the_kits() {
        let jitter = kit_defaults().get("resubscribeJitter").unwrap().clone();
        let step = Duration::from_millis(1000);
        assert_eq!(
            jittered(step, 0.0),
            step.mul_f64(jitter.get("mostFraction").and_then(Value::as_f64).unwrap())
        );
        assert_eq!(
            jittered(step, 1.0),
            step.mul_f64(jitter.get("leastFraction").and_then(Value::as_f64).unwrap())
        );
    }

    #[test]
    fn only_the_kits_refused_close_codes_turn_the_caller_away() {
        use tokio_tungstenite::tungstenite::protocol::frame::coding::CloseCode;
        let codes = kit_defaults().get("closeCodes").unwrap().clone();
        let frame = |code: u16| CloseFrame {
            code: CloseCode::from(code),
            reason: "".into(),
        };
        for (code, refusal) in codes.get("refused").and_then(Value::as_object).unwrap().iter() {
            let code: u16 = code.as_str().unwrap().parse().unwrap();
            assert_eq!(
                refused_close(Some(&frame(code))).map(|p| p.code).as_deref(),
                refusal.as_str(),
                "{code}"
            );
        }
        for code in codes.get("transient").and_then(Value::as_array).unwrap() {
            let code = code.as_f64().unwrap() as u16;
            assert_eq!(refused_close(Some(&frame(code))), None, "{code}");
        }
    }

    #[test]
    fn only_4401_and_4403_are_refusals() {
        use tokio_tungstenite::tungstenite::protocol::frame::coding::CloseCode;
        let frame = |code: u16| CloseFrame {
            code: CloseCode::from(code),
            reason: "".into(),
        };

        assert_eq!(
            refused_close(Some(&frame(4401))).map(|p| p.code),
            Some("UNAUTHENTICATED".to_owned())
        );
        assert_eq!(
            refused_close(Some(&frame(4403))),
            Some(ServerProblem {
                code: "FORBIDDEN".into(),
                message: "The host refused the socket: 4403.".into(),
            })
        );
        assert_eq!(refused_close(Some(&frame(1011))), None);
        assert_eq!(refused_close(Some(&frame(4500))), None);
        assert_eq!(refused_close(None), None);
        assert_eq!(refused_upgrade(401).map(|p| p.code), Some("UNAUTHENTICATED".to_owned()));
        assert_eq!(refused_upgrade(502), None);
    }

    #[tokio::test]
    async fn a_connection_never_acknowledged_is_given_up_after_the_connect_timeout() {
        let (port, mut heard) = recording_host(|_| Reply::Silent).await;
        let mut given = options(
            &format!("http://127.0.0.1:{port}/graphql"),
            &format!("ws://127.0.0.1:{port}/graphql"),
        );
        given.connect_timeout = Duration::from_millis(100);
        given.resubscribe_delays = Some(vec![Duration::from_millis(10)]);
        let server = GraphQLMachineServer::new(given).unwrap();

        let _stream = server.subscribe("i-1".into(), Arc::new(|_| {}));
        let wait = Duration::from_secs(10);
        tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        let again = tokio::time::timeout(wait, heard.recv()).await;

        assert!(again.is_ok(), "the first connection was never given up");
    }

    #[test]
    fn the_connect_timeout_is_ten_seconds_by_default() {
        let given = options("https://api.example.com/graphql", "wss://api.example.com/graphql");
        assert_eq!(given.connect_timeout, Duration::from_secs(10));
    }

    // A host on a loopback port that answers every request with a body of `size` bytes, with or without its length.
    async fn large_answer_host(size: usize, say_length: bool) -> u16 {
        use tokio::io::{AsyncReadExt, AsyncWriteExt};

        let listener = tokio::net::TcpListener::bind("127.0.0.1:0").await.unwrap();
        let port = listener.local_addr().unwrap().port();
        tokio::spawn(async move {
            loop {
                let (mut tcp, _) = listener.accept().await.unwrap();
                tokio::spawn(async move {
                    let mut request = Vec::new();
                    let mut buffer = [0u8; 4096];
                    while !request.windows(4).any(|w| w == b"\r\n\r\n") {
                        let Ok(n) = tcp.read(&mut buffer).await else { return };
                        if n == 0 {
                            return;
                        }
                        request.extend_from_slice(&buffer[..n]);
                    }
                    let body = format!(r#"{{"data":{{"pad":"{}"}}}}"#, "x".repeat(size));
                    let head = if say_length {
                        format!(
                            "HTTP/1.1 200 OK\r\ncontent-length: {}\r\nconnection: close\r\n\r\n",
                            body.len()
                        )
                    } else {
                        "HTTP/1.1 200 OK\r\nconnection: close\r\n\r\n".to_owned()
                    };
                    let _ = tcp.write_all(head.as_bytes()).await;
                    let _ = tcp.write_all(body.as_bytes()).await;
                    let _ = tcp.shutdown().await;
                });
            }
        });
        port
    }

    fn with_get(mut given: GraphQLMachineServerOptions) -> GraphQLMachineServerOptions {
        given.documents.push(ManifestDocument {
            id: "get-1".into(),
            operation: "get".into(),
            document: "query Get($id: UUID!) { x }".into(),
        });
        given
    }

    #[tokio::test]
    async fn a_response_larger_than_the_limit_fails_the_request() {
        for say_length in [true, false] {
            let port = large_answer_host(64 * 1024, say_length).await;
            let mut given = with_get(options(
                &format!("http://127.0.0.1:{port}/graphql"),
                &format!("ws://127.0.0.1:{port}/graphql"),
            ));
            given.max_message_size = 1024;
            let server = GraphQLMachineServer::new(given).unwrap();

            let Err(error) = server.get("i-1".into()).await else {
                panic!("a body over the limit was read");
            };

            assert!(error.0.contains("larger than 1024"), "{}", error.0);
        }
    }

    #[tokio::test]
    async fn a_response_within_the_limit_is_read() {
        let port = large_answer_host(512, false).await;
        let mut given = with_get(options(
            &format!("http://127.0.0.1:{port}/graphql"),
            &format!("ws://127.0.0.1:{port}/graphql"),
        ));
        given.max_message_size = 1024;
        let server = GraphQLMachineServer::new(given).unwrap();

        let answer = server.get("i-1".into()).await.unwrap();

        assert!(matches!(answer, ServerAnswer::Refused(p) if p.code == codes::NOT_FOUND));
    }

    #[tokio::test]
    async fn a_socket_message_larger_than_the_limit_ends_the_stream() {
        let (port, mut heard) = recording_host(|n| if n == 0 { Reply::Flood } else { Reply::Silent }).await;
        let mut given = options(
            &format!("http://127.0.0.1:{port}/graphql"),
            &format!("ws://127.0.0.1:{port}/graphql"),
        );
        given.max_message_size = 1024;
        given.resubscribe_delays = Some(vec![Duration::from_millis(10)]);
        let server = GraphQLMachineServer::new(given).unwrap();

        let _stream = server.subscribe("i-1".into(), Arc::new(|_| {}));
        let wait = Duration::from_secs(10);
        tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        let again = tokio::time::timeout(wait, heard.recv()).await;

        assert!(again.is_ok(), "the stream outlived a message over the limit");
    }

    // A host on a loopback port that reads each request and never finishes answering it: with `send_head`, it sends
    // the status line and headers of a long body and then nothing more.
    async fn stalled_host(send_head: bool) -> u16 {
        use tokio::io::{AsyncReadExt, AsyncWriteExt};

        let listener = tokio::net::TcpListener::bind("127.0.0.1:0").await.unwrap();
        let port = listener.local_addr().unwrap().port();
        tokio::spawn(async move {
            loop {
                let (mut tcp, _) = listener.accept().await.unwrap();
                tokio::spawn(async move {
                    let mut buffer = [0u8; 4096];
                    let _ = tcp.read(&mut buffer).await;
                    if send_head {
                        let _ = tcp.write_all(b"HTTP/1.1 200 OK\r\ncontent-length: 1000\r\n\r\n{").await;
                    }
                    tokio::time::sleep(Duration::from_secs(60)).await;
                    drop(tcp);
                });
            }
        });
        port
    }

    #[tokio::test]
    async fn a_request_the_host_never_answers_fails_after_the_request_timeout() {
        for send_head in [false, true] {
            let port = stalled_host(send_head).await;
            let mut given = with_get(options(
                &format!("http://127.0.0.1:{port}/graphql"),
                &format!("ws://127.0.0.1:{port}/graphql"),
            ));
            given.request_timeout = Duration::from_millis(200);
            let server = GraphQLMachineServer::new(given).unwrap();

            let answered = tokio::time::timeout(Duration::from_secs(10), server.get("i-1".into())).await;

            let Ok(Err(error)) = answered else {
                panic!("the request was not given up (head sent: {send_head})");
            };
            assert!(error.0.contains("did not answer within 200 ms"), "{}", error.0);
        }
    }

    // A server built without a request timeout gives a request up after the default, on a clock the test holds.
    #[tokio::test(start_paused = true)]
    async fn a_server_built_without_a_request_timeout_gives_a_request_up_after_thirty_seconds() {
        let mut given = with_get(options("http://127.0.0.1:9/graphql", "ws://127.0.0.1:9/graphql"));
        given.headers = Some(Arc::new(|| Box::pin(std::future::pending())));
        let server = GraphQLMachineServer::new(given).unwrap();
        let started = tokio::time::Instant::now();

        let Err(error) = server.get("i-1".into()).await else {
            panic!("the request was answered");
        };

        assert_eq!(started.elapsed(), DEFAULT_REQUEST_TIMEOUT);
        assert!(error.0.contains("did not answer within 30000 ms"), "{}", error.0);
    }

    #[tokio::test]
    async fn a_headers_provider_that_never_answers_fails_the_request_within_the_request_timeout() {
        let mut given = with_get(options("http://127.0.0.1:9/graphql", "ws://127.0.0.1:9/graphql"));
        given.headers = Some(Arc::new(|| Box::pin(std::future::pending())));
        given.request_timeout = Duration::from_millis(200);
        let server = GraphQLMachineServer::new(given).unwrap();

        let answered = tokio::time::timeout(Duration::from_secs(10), server.get("i-1".into())).await;

        let Ok(Err(error)) = answered else {
            panic!("the request outlived its timeout while the headers were asked for");
        };
        assert!(error.0.contains("did not answer within 200 ms"), "{}", error.0);
    }

    #[test]
    fn a_due_time_is_read_only_as_an_instant_with_its_offset() {
        let read = |due: &str| {
            let answer = Value::parse(&format!(
                r#"{{"id":"i-1","revision":1,"state":"Locked","context":{{}},"dueAt":{due},"dueAtKnown":true}}"#
            ))
            .unwrap();
            answer_of(&answer).map(|a| match a {
                ServerAnswer::Stored { snapshot, .. } => snapshot.due_at,
                ServerAnswer::Refused(p) => panic!("{p:?}"),
            })
        };

        for due in [
            "2026-10-22T10:10:00Z",
            "2026-10-22T12:10:00.000+02:00",
            "2026-10-22T05:20:00-05:00",
            "2024-02-29T23:59:59.1234567Z",
            "2026-10-23T00:10:00+14:00",
            "2026-10-21T20:20:00-14:00",
        ] {
            assert_eq!(read(&format!("\"{due}\"")), Ok(DueAt::At(due.to_owned())), "{due}");
        }
        assert_eq!(read("null"), Ok(DueAt::None));
        for due in [
            "\"not a time\"",
            "\"2026-10-22T10:10:00\"",
            "\"2026-10-22\"",
            "\"2026-13-01T00:00:00Z\"",
            "\"2025-02-29T00:00:00Z\"",
            "\"2026-10-22T24:00:00Z\"",
            "\"2026-10-22T10:10:00.Z\"",
            "\"2026-10-22T10:10:00+0200\"",
            "\"2026-10-22T10:10:00Z \"",
            "\"2026-10-22T10:10:00+02:00:00\"",
            "\"2026-10-22t10:10:00Z\"",
            "\"2026-10-22T10:10:00z\"",
            "\"2026-10-22T10:10:00+14:01\"",
            "\"2026-10-22T10:10:00+20:00\"",
            "\"0000-01-01T00:00:00Z\"",
            "5",
            "true",
            "{}",
        ] {
            let Err(error) = read(due) else {
                panic!("the dueAt {due} was read");
            };
            assert!(error.0.contains("dueAt"), "{}", error.0);
        }
    }

    #[test]
    fn a_revision_is_read_only_as_an_integer() {
        let read = |revision: &str| {
            let answer = Value::parse(&format!(
                r#"{{"id":"i-1","revision":{revision},"state":"Locked","context":{{}}}}"#
            ))
            .unwrap();
            answer_of(&answer).map(|a| match a {
                ServerAnswer::Stored { snapshot, .. } => snapshot.revision,
                ServerAnswer::Refused(p) => panic!("{p:?}"),
            })
        };

        assert_eq!(read("7"), Ok(Some(7)));
        assert_eq!(read("0"), Ok(Some(0)));
        assert_eq!(read("9007199254740991"), Ok(Some(9_007_199_254_740_991)));
        for revision in ["4.5", "1e19", "-1e19", "-1", "\"7\"", "true"] {
            let Err(error) = read(revision) else {
                panic!("the revision {revision} was read");
            };
            assert!(error.0.contains("revision"), "{}", error.0);
        }
    }

    #[tokio::test]
    async fn an_acknowledged_socket_that_goes_silent_is_opened_again() {
        let (port, mut heard) = recording_host(|_| Reply::Acknowledge).await;
        let mut given = options(
            &format!("http://127.0.0.1:{port}/graphql"),
            &format!("ws://127.0.0.1:{port}/graphql"),
        );
        given.idle_timeout = Duration::from_millis(200);
        given.resubscribe_delays = Some(vec![Duration::from_millis(10)]);
        let server = GraphQLMachineServer::new(given).unwrap();

        let _stream = server.subscribe("i-1".into(), Arc::new(|_| {}));
        let wait = Duration::from_secs(10);
        tokio::time::timeout(wait, heard.recv()).await.unwrap().unwrap();
        let again = tokio::time::timeout(wait, heard.recv()).await;

        assert!(again.is_ok(), "the silent socket was never given up");
    }

    #[tokio::test]
    async fn a_socket_whose_host_answers_the_ping_is_kept() {
        let (port, mut heard) = recording_host(|_| Reply::Pong).await;
        let mut given = options(
            &format!("http://127.0.0.1:{port}/graphql"),
            &format!("ws://127.0.0.1:{port}/graphql"),
        );
        given.idle_timeout = Duration::from_millis(200);
        given.resubscribe_delays = Some(vec![Duration::from_millis(10)]);
        let server = GraphQLMachineServer::new(given).unwrap();

        let _stream = server.subscribe("i-1".into(), Arc::new(|_| {}));
        tokio::time::timeout(Duration::from_secs(10), heard.recv())
            .await
            .unwrap()
            .unwrap();
        let again = tokio::time::timeout(Duration::from_millis(1000), heard.recv()).await;

        assert!(again.is_err(), "a socket that answered every ping was opened again");
    }

    #[test]
    fn a_stream_asked_for_outside_a_runtime_is_refused_not_panicked() {
        let server = GraphQLMachineServer::new(options(
            "https://api.example.com/graphql",
            "wss://api.example.com/graphql",
        ))
        .unwrap();
        let delivered = Arc::new(std::sync::Mutex::new(Vec::new()));
        let into = delivered.clone();

        let stream = server.subscribe("i-1".into(), Arc::new(move |m| into.lock().unwrap().push(m)));
        drop(stream);

        let delivered = delivered.lock().unwrap();
        assert!(
            matches!(&delivered[..], [StreamMessage::Ended { reason: StreamEndReason::Failed, problem: p }] if p.code == codes::TRANSPORT_ERROR),
            "{delivered:?}"
        );
    }

    #[test]
    fn a_stream_runs_on_the_runtime_the_options_name() {
        let runtime = tokio::runtime::Runtime::new().unwrap();
        let mut given = options("https://api.example.com/graphql", "wss://api.example.com/graphql");
        given.runtime = Some(runtime.handle().clone());
        let server = GraphQLMachineServer::new(given).unwrap();
        let delivered = Arc::new(std::sync::Mutex::new(Vec::new()));
        let into = delivered.clone();

        let stream = server.subscribe("i-1".into(), Arc::new(move |m| into.lock().unwrap().push(m)));
        drop(stream);

        assert!(delivered.lock().unwrap().is_empty());
    }

    #[tokio::test]
    async fn a_stream_the_host_refuses_with_a_graphql_error_ends_for_good() {
        let cases: [(Replies, &str); 5] = [
            (|_| Reply::NextError("TRAX_AUTHORIZATION"), "FORBIDDEN"),
            (|_| Reply::NextError("AUTH_NOT_AUTHORIZED"), "FORBIDDEN"),
            (|_| Reply::NextError("AUTH_NOT_AUTHENTICATED"), "UNAUTHENTICATED"),
            (|_| Reply::ErrorMessage("TRAX_AUTHORIZATION"), "FORBIDDEN"),
            (|_| Reply::ErrorMessage("AUTH_NOT_AUTHENTICATED"), "UNAUTHENTICATED"),
        ];
        for (reply, code) in cases {
            let (port, mut heard) = recording_host(reply).await;
            let (delivered, again) = follow(port, Vec::new(), &mut heard).await;

            assert!(
                matches!(&delivered, Some(StreamMessage::Refused(p)) if p.code == code),
                "{delivered:?}"
            );
            assert!(again.is_err(), "the refused stream was subscribed again");
        }
    }

    #[tokio::test]
    async fn a_stream_error_whose_code_the_caller_marked_terminal_ends_for_good_with_that_code() {
        let (port, mut heard) = recording_host(|_| Reply::NextError("CONNECTION_CHANGED")).await;

        let (delivered, again) = follow(port, vec!["CONNECTION_CHANGED".into()], &mut heard).await;

        assert!(
            matches!(&delivered, Some(StreamMessage::Refused(p)) if p.code == "CONNECTION_CHANGED"),
            "{delivered:?}"
        );
        assert!(again.is_err(), "the stream was subscribed again");
    }

    #[tokio::test]
    async fn a_stream_error_coded_client_outdated_ends_for_good_as_a_next_does() {
        for reply in [(|_| Reply::ErrorMessage("CLIENT_OUTDATED")) as Replies, |_| {
            Reply::NextError("CLIENT_OUTDATED")
        }] {
            let (port, mut heard) = recording_host(reply).await;

            let (delivered, again) = follow(port, Vec::new(), &mut heard).await;

            assert_eq!(delivered, Some(StreamMessage::ClientOutdated));
            assert!(again.is_err(), "the outdated stream was subscribed again");
        }
    }

    #[tokio::test]
    async fn a_stream_error_with_another_code_is_subscribed_again() {
        let (port, mut heard) = recording_host(|_| Reply::NextError("CONNECTION_CHANGED")).await;

        let (delivered, again) = follow(port, Vec::new(), &mut heard).await;

        assert_eq!(delivered, None);
        assert!(again.is_ok(), "the stream was never subscribed again");
    }

    // Follows "i-1" on the host at `port` with these terminal codes, and answers what the stream delivered within a
    // second of its first connection and whether a second connection came in that time.
    async fn follow(
        port: u16,
        terminal: Vec<String>,
        heard: &mut Heard,
    ) -> (
        Option<StreamMessage>,
        Result<Option<(Option<String>, Option<String>)>, tokio::time::error::Elapsed>,
    ) {
        let mut given = options(
            &format!("http://127.0.0.1:{port}/graphql"),
            &format!("ws://127.0.0.1:{port}/graphql"),
        );
        given.resubscribe_delays = Some(vec![Duration::from_millis(10)]);
        given.terminal_stream_errors = terminal;
        let server = GraphQLMachineServer::new(given).unwrap();
        let (deliver, mut delivered) = tokio::sync::mpsc::unbounded_channel();
        let _stream = server.subscribe(
            "i-1".into(),
            Arc::new(move |message| {
                let _ = deliver.send(message);
            }),
        );
        tokio::time::timeout(Duration::from_secs(10), heard.recv())
            .await
            .unwrap()
            .unwrap();
        let again = tokio::time::timeout(Duration::from_millis(1000), heard.recv()).await;
        (delivered.try_recv().ok(), again)
    }

    #[test]
    fn the_idle_timeout_is_sixty_seconds_by_default() {
        let given = options("https://api.example.com/graphql", "wss://api.example.com/graphql");
        assert_eq!(given.idle_timeout, Duration::from_secs(60));
    }

    #[test]
    fn the_request_timeout_is_thirty_seconds_by_default() {
        let given = options("https://api.example.com/graphql", "wss://api.example.com/graphql");
        assert_eq!(given.request_timeout, Duration::from_secs(30));
    }

    #[test]
    fn the_limit_is_sixteen_mebibytes_by_default() {
        let given = options("https://api.example.com/graphql", "wss://api.example.com/graphql");
        assert_eq!(given.max_message_size, 16 * 1024 * 1024);
    }
}
