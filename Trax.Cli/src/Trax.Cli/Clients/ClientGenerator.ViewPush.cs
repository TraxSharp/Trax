using System.Text;
using Trax.StateMachine;

namespace Trax.Cli.Clients;

internal sealed partial class ClientGenerator
{
    // A view's push: its persisted id, and a function that subscribes to it over the client's socket and hands each
    // view it is sent to onView, as followRunProgress hands each event of a run. names is ViewNames' list with the push.
    private static string ViewPush(string view, ClientManifestDocument push, string[] names)
    {
        var field = view + "ViewChanged";
        var sb = new StringBuilder();
        sb.Append(
            $"/** The persisted id of the push of the view '{EscapeDocText(view)}', which the host registered. */\n"
        );
        sb.Append($"export const {names[4]} = {TypeScript.Literal(push.Id)};\n\n");
        sb.Append(
            TypeScript.Doc(
                $"Pushes the view '{view}' to you: as it reads now, then again whenever a write changes what it shows "
                    + "you. onEnd is called once, with nothing when the host completes the stream and with the error "
                    + "otherwise; a caller who is not one of its readers ends it with `FORBIDDEN`. Returns the "
                    + "function that stops it."
            )
        );
        sb.Append(
            $$"""
            export function {{names[3]}}(
              onView: (view: {{names[1]}}) => void,
              onEnd?: (error?: unknown) => void,
            ): () => void {
              const payload = { query: "", id: {{names[4]}}, variables: {} };
              const generation = traxGeneration();
              // A stream ended by configureTrax closing its socket says so, rather than reading as the view's end.
              const end = (error?: unknown) =>
                onEnd?.(
                  generation === traxGeneration()
                    ? error
                    : new TraxOperationError("CONNECTION_CHANGED", "configureTrax was called while watching this view: watch it again."),
                );
              // Set once a frame has ended the stream (a refusal, or neither data nor an error), which then says nothing more.
              let failed = false;
              const fail = (error: TraxOperationError) => {
                failed = true;
                stop();
                end(error);
              };
              const stop = traxSocket().subscribe<{ {{field}}: {{names[1]}} }>(payload, {
                next: (result) => {
                  if (failed) return;
                  const error = result.errors?.[0];
                  if (error) fail(new TraxOperationError(error.extensions?.code as string | undefined, error.message));
                  else if (typeof result.data === "object" && result.data !== null) onView(result.data.{{field}});
                  else fail(new TraxOperationError(undefined, "The host sent a frame with neither data nor an error."));
                },
                error: (error) => {
                  if (!failed) end(error);
                },
                complete: () => {
                  if (!failed) end();
                },
              });
              return stop;
            }


            """
        );
        return sb.ToString();
    }
}
