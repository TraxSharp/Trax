import { configureApi } from "./api/http";

// Where the hub is: from the build's environment, or the hub `dotnet run` starts.
const HUB = import.meta.env.VITE_HUB_URL ?? "http://localhost:5080";

// Signs in with a Development token from the hub, as a customer or as staff. Every request carries
// the token. A deployed storefront gets its token from the identity provider the hub trusts instead.
export async function signIn(user: string, staff = false): Promise<void> {
  const token = await (await fetch(`${HUB}/dev/token/${user}${staff ? "?staff=true" : ""}`)).text();
  configureApi({ baseUrl: HUB, token, user });
}
