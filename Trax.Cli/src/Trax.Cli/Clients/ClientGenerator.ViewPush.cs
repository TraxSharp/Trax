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
        var (watch, result, pushId, hook) = (names[3], names[1], names[4], names[5]);
        sb.Append(
            $$"""
            export function {{watch}}(
              onView: (view: {{result}}) => void,
              onEnd?: (error?: unknown) => void,
            ): () => void {
              return trax.followDocument({{pushId}}, {}, "{{field}}", onView, onEnd, "watching this view: watch it again");
            }

            /**
             * The view '{{EscapeDocText(
                view
            )}}' as the host last pushed it to you, kept current while the component is
             * mounted: `view` is null until the first push, and `error` says why the host ended the stream. It is
             * watched again over the new connection after configureTrax.
             */
            export const {{hook}}: () => ViewState<{{result}}> = createViewHook(trax, {{watch}});


            """
        );
        return sb.ToString();
    }
}
