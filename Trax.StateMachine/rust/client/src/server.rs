//! The seam between the controller and a host: the operations of one served machine and its change stream.

use std::fmt;
use std::future::Future;

use trax_state_machine::{Map, Value};

/// One snapshot of an instance as the server stored it, with the values that travel beside it rather than in its
/// canonical wire.
#[derive(Clone, Debug, PartialEq)]
pub struct ServerSnapshot {
    /// The row's incarnation: deleting the instance and creating it again gives a new one, which restarts the
    /// revision. `None` when the answer does not carry it (an event's or a read's answer).
    pub row_id: Option<String>,
    /// Bumped by the database on every write of the instance. `None` when the store records none: the snapshot cannot
    /// be ordered, so it is never dropped as stale, and whatever comes after it is taken.
    pub revision: Option<i64>,
    /// The state the instance is in.
    pub state: String,
    /// The state's context, with no member whose value is null.
    pub context: Map,
    /// When the state's timer is due.
    pub due_at: DueAt,
}

/// What an answer says about the state's timer.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum DueAt {
    /// The answer does not know (it does not carry the due time, or replays a request the instance has moved past).
    Unknown,
    /// The state has no timer, or the server cleared it.
    None,
    /// When the timer is due, as the server wrote it (ISO-8601).
    At(String),
}

/// A refusal, as a value. `code` is the contract (`GUARD_FAILED`); the message is for a person.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ServerProblem {
    /// The code, which is contract.
    pub code: String,
    /// What went wrong, for people.
    pub message: String,
}

/// What the server answered a start, an event or a read with.
#[derive(Clone, Debug, PartialEq)]
pub enum ServerAnswer {
    /// What the server stored, and the instance's id on a start's answer.
    Stored {
        /// The instance's id, on a start's answer.
        id: Option<String>,
        /// What the server stored.
        snapshot: ServerSnapshot,
    },
    /// The server refused.
    Refused(ServerProblem),
}

/// A request that did not get through, or whose answer did not come back. The controller reports it as
/// `TRANSPORT_ERROR`.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct TransportError(pub String);

impl fmt::Display for TransportError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.0)
    }
}

impl std::error::Error for TransportError {}

/// What an instance's change stream delivers.
#[derive(Clone, Debug, PartialEq)]
pub enum StreamMessage {
    /// The instance as it is now. The first message of every new stream is one.
    Changed(ServerSnapshot),
    /// The instance is gone. `not_found` when the server answered `NOT_FOUND`, which it answers alike for an
    /// instance that is missing and one that is not the caller's; false when it was deleted.
    Gone {
        /// Whether the server answered `NOT_FOUND` rather than saying the instance was deleted.
        not_found: bool,
    },
    /// The server asks for the instance to be read again: anything may have been missed.
    Reload,
    /// The server no longer serves this client's version of the machine: a push, or a `next` or `error` coded
    /// `CLIENT_OUTDATED`.
    ClientOutdated,
    /// The host refused the socket or the stream: it closed the socket with 4401 or 4403, answered its upgrade 401 or
    /// 403, or answered the stream with an error whose code is `AUTH_NOT_AUTHENTICATED`, `TRAX_AUTHORIZATION` or
    /// `AUTH_NOT_AUTHORIZED`. Subscribing again would get the same answer. The code is `UNAUTHENTICATED` for 4401, 401
    /// and `AUTH_NOT_AUTHENTICATED`, `FORBIDDEN` for the rest; a stream error whose code the caller marked terminal
    /// keeps its code.
    Refused(ServerProblem),
    /// The stream ended for good for a reason other than the host finishing it or refusing it: it was
    /// [`StreamEndReason::Lost`] (the socket kept dropping it past
    /// [`max_resubscribe_attempts`](crate::GraphQLMachineServerOptions::max_resubscribe_attempts) tries in a row) or
    /// [`StreamEndReason::Failed`] (it could not be followed at all). The code is `STREAM_LOST` for a lost stream and
    /// `TRANSPORT_ERROR` for a failed one; the controller stops with it.
    Ended {
        /// Why it ended: [`StreamEndReason::Lost`] or [`StreamEndReason::Failed`].
        reason: StreamEndReason,
        /// The code and message the controller stops with.
        problem: ServerProblem,
    },
}

impl StreamMessage {
    /// Why the stream ended, when this message ends it; `None` for a message after which it goes on.
    /// [`Gone`](StreamMessage::Gone) is [`Completed`](StreamEndReason::Completed),
    /// [`ClientOutdated`](StreamMessage::ClientOutdated) and [`Refused`](StreamMessage::Refused) are
    /// [`Refused`](StreamEndReason::Refused), and [`Ended`](StreamMessage::Ended) carries its own.
    pub fn end_reason(&self) -> Option<StreamEndReason> {
        match self {
            StreamMessage::Changed(_) | StreamMessage::Reload => None,
            StreamMessage::Gone { .. } => Some(StreamEndReason::Completed),
            StreamMessage::ClientOutdated | StreamMessage::Refused(_) => Some(StreamEndReason::Refused),
            StreamMessage::Ended { reason, .. } => Some(*reason),
        }
    }
}

/// Why a change stream ended for good: the same four reasons in the Rust, TypeScript and C# clients.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum StreamEndReason {
    /// The host finished it: the instance is gone, or the server answered `NOT_FOUND`.
    Completed,
    /// The host turned the caller away (4401 or 4403, an upgrade answered 401 or 403, an authorization error, a code
    /// the caller marked terminal, or `CLIENT_OUTDATED`). It is not subscribed again: the host would answer the same.
    Refused,
    /// The socket kept dropping the stream, and it could not be subscribed again within
    /// [`max_resubscribe_attempts`](crate::GraphQLMachineServerOptions::max_resubscribe_attempts) tries in a row.
    Lost,
    /// Anything else that ended it: a stream asked for outside a tokio runtime, or a server whose `subscribe` panicked.
    Failed,
}

/// One event, as the controller sends it.
#[derive(Clone, Debug, PartialEq)]
pub struct EventRequest {
    /// The instance's id.
    pub id: String,
    /// The event's trigger.
    pub trigger: String,
    /// Its input, when it takes one.
    pub input: Option<Value>,
    /// The request id it is sent under, which a retry sends again.
    pub request_id: String,
    /// The canonical wire of the snapshot the client predicted, which the server compares with its own.
    pub client_result: Option<String>,
}

/// Where a stream delivers its messages. Cloned into whatever task reads the stream.
pub type StreamSink = std::sync::Arc<dyn Fn(StreamMessage) + Send + Sync>;

/// A stream the controller listens to. Dropping it closes the stream.
pub trait Subscription: Send {}

/// The operations of one machine a host serves, and its change stream: what a
/// [`ServerMachineController`](crate::ServerMachineController) drives one instance through. A refusal is
/// `Ok(ServerAnswer::Refused)`; a request that did not get through is `Err`, and so is one that panics (under
/// `panic = "unwind"`). [`GraphQLMachineServer`](crate::GraphQLMachineServer) is the one over a host's typed `machines`
/// root.
pub trait MachineServer: Send + Sync + 'static {
    /// Creates an instance from the machine's start. A retry under the same request id answers the same instance.
    fn start(
        &self,
        input: Option<Value>,
        request_id: String,
    ) -> impl Future<Output = Result<ServerAnswer, TransportError>> + Send;

    /// Fires one event.
    fn event(&self, request: EventRequest) -> impl Future<Output = Result<ServerAnswer, TransportError>> + Send;

    /// Reads the instance; refused with `NOT_FOUND` when there is none the caller may read.
    fn get(&self, id: String) -> impl Future<Output = Result<ServerAnswer, TransportError>> + Send;

    /// Listens to the instance's changes. A stream that ends without saying why is subscribed again by the server,
    /// so `sink` hears only of what the controller must act on. One that panics stops the controller with
    /// `TRANSPORT_ERROR`.
    fn subscribe(&self, id: String, sink: StreamSink) -> Box<dyn Subscription>;
}
