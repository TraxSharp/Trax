# The same four changes, on both shops

Each folder holds one change made twice, from the same starting point: once to the book's shop written
with Trax (`Trax.Samples/book/Shopfront`, `trax.patch`) and once to the same shop written by hand
(`Trax.Samples/book/ShopfrontPlain`, `plain.patch`). The starting point is both shops with staff
deciding returns and the support agent in place. Each side was put back after its patch was saved,
so no change builds on another.

| Folder | The change |
|---|---|
| `1-return-window` | A return is sent within 30 days of the order; later, it is refused with "Returns close 30 days after the order." |
| `2-gift-message` | Checkout takes an optional gift message with the payment, at most 200 characters ("A gift message is at most 200 characters." past that), shows it in the checkout's context, and the storefront sends it. |
| `3-finance-role` | A `Finance` role reads every order and every return and moves none of them. |
| `4-rename-payment-move` | The checkout move `ChoosePayment` is `SetPayment` wherever a caller sees it, the storefront included. |

`Trax.Docs/tools/figures/draw.py` counts the lines each patch adds and removes, leaving out the files
`generated.txt` lists, and draws `Trax.Docs/images/one-change.svg` and
`Trax.Website/src/data/one-change.json` from them.

## How each side does it

1. **Return window.** Plain: the send looks up when the order was placed and refuses with
   `GUARD_FAILED`. Trax: a second guard on `Send` in the lexicon, `lookup orderedAt was at most 30
   days ago`, and `Lookup: orderedAt from orderId`, which names the field the hub's lookup is given.
   The hub registers the lookup as a delegate (`StateMachineOptions.Lookup`) that reads the order's
   date by that id. A scenario says what the customer is told, and it runs against the hub too: the
   feature hooks arrange the lookup (`TraxFeatureDriverOptions.Arrange`) by placing an order that
   long ago and filling the return in for it. On the hub a return that names no order yet fails the
   window, since a delegate lookup given an empty field fails its guard, so the two scenarios that
   send a return to be checked also say it is in the window. Both sides look the order up by its id
   alone: the support agent, who also sends returns, reads no orders. An id that names no order
   passes the window on both sides and is left to the check; the delegate answers the time of the
   send for it.
2. **Gift message.** Both: an optional `giftMessage` on the payment move. Trax: a second
   `When(...).Because(...)` on the move, `AbsentOr().LengthAtMost(200)`, so "Choose how to pay."
   stays as it is, and the new field beside the token in its `SetFromInput`. The differential
   corpus's samples come from the rules, and the tests send the move through the generated C#
   client. Plain: a database column and migration, the rule twice, in C# and in the page's copy of
   the rules.
3. **Finance role.** Orders: both add the role to the orders' query filter; Trax asks
   `TraxCaller.IsInRole`, so no caller type changes. Returns: Trax adds the actor to the lexicon's
   `Read by:` and a feature with three scenarios, finance reading a return and refused accepting and
   sending one, which the hub runs. Plain: its staff routes let finance read and keep the moves
   staff only, and its tests run the same feature through a new step.
4. **Rename.** A search and replace on both sides, then regeneration on the Trax side.

## How the patches were made

- Both patches are `diff -ruN` against a copy of the shop taken before the first change, run from
  the worktree root, so both paths are relative to it (`git apply -p0`). `generated.txt` lists the
  files in `trax.patch` that a command wrote: `machines/` (`trax machine from-gherkin`, `trax
  machine generate`), `web/src/trax/` (the hub's client manifest, then `trax client`) and
  `tests/Shopfront.Tests/Generated/` (`trax client --target dotnet`). Everything else in either
  patch was written by hand. The plain shop has nothing generated.
- The generated files were not edited by hand. The generators ran in the runner VM: a throwaway
  test in the shop's tests wrote the checkout's IR and corpus, derived the machines from the
  features and exported the hub's client manifest, and a throwaway test in Trax.Cli's tests ran
  `trax client` for TypeScript and .NET; each printed the files it wrote, which were then written
  to the checkout. Run on a change that does not touch the checkout, the checkout's files came out
  unchanged, so they write what the book's commands write.
- The plain tests run Shopfront's feature files. A scenario a change adds to them is in
  `trax.patch` only, and the plain run used it from there. The plain run of change 1 used the
  scenario as an earlier `trax.patch` wrote it, before the Trax side said "is in the return
  window" in the two scenarios that send a return to be checked; the plain steps do not read that
  line.
- After each change, `trax-test book-sample` or `trax-test book-sample-plain` was green: the .NET
  tests, then the storefront's tests and build. The plain side's C# passed `trax-test format
  Trax.Samples`; `book/Shopfront` is outside csharpier (`Trax.Samples/.csharpierignore`), as the book
  prints it.
- The Trax patches change the shop only. The book's pages were not changed, so with a patch applied
  `BookSampleIsTheBookTests` in `Trax.Docs` fails for every changed file a page prints.
