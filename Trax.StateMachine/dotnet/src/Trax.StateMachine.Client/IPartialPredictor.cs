using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Trax.StateMachine.Client;

// A predictor that cannot tell what every event leads to: one built from the IR, which holds no handler for a custom
// rule, and any that meets a lookup or the time of the move. The controller sends such an event with no prediction.
internal interface IPartialPredictor
{
    bool Predicts(string state, string trigger);

    // Whether the event rests on the time of the move alone: predicted with the device's clock, to show.
    bool Clocked(string state, string trigger);

    AdvanceResult Advance(Snapshot snapshot, string trigger, JsonNode? input, Facts facts);

    bool CanFire(Snapshot snapshot, string trigger, JsonNode? input, Facts facts);
}
