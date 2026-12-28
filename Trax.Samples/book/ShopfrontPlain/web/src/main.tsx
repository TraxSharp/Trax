import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { App } from "./App";
import { signIn } from "./connection";
import { StaffReturns } from "./Returns";

// The storefront signs in as Ada; ?staff opens the staff page, signed in as Bo.
const staff = new URLSearchParams(location.search).has("staff");

signIn(staff ? "bo" : "ada", staff).then(() =>
  createRoot(document.getElementById("root")!).render(
    <StrictMode>{staff ? <StaffReturns /> : <App />}</StrictMode>,
  ),
);
