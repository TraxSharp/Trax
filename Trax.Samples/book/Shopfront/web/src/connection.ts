import { configureTrax } from "./trax/index.g";

// Where the hub is: from the build's environment, or the hub `dotnet run` starts.
const HUB = import.meta.env.VITE_HUB_URL ?? "http://localhost:5080";

// Signs in with a Development token from the hub, as a customer or as staff, and points the
// generated client at it. A deployed storefront gets its token from the identity provider the hub
// trusts instead.
export async function signIn(user: string, staff = false): Promise<void> {
  const answer = await fetch(`${HUB}/dev/token`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ name: user, roles: [staff ? "Staff" : "Customer"] }),
  });
  const { token } = (await answer.json()) as { token: string };
  configureTrax({ hub: HUB, token, user });
}
