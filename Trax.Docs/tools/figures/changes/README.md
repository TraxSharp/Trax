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

`Trax.Docs/tools/figures/draw.py` counts each patch, leaving out the files `generated.txt` lists, and
draws `Trax.Docs/images/one-change.svg` and `Trax.Website/src/data/one-change.json` from the counts. It
prints the table below; paste it here and into `Trax.Docs/reference/with-trax-and-without.md` after a rerun.

| Change | Side | Lines +/- | Tokens +/- | Files touched | Files to read | Their lines | Their tokens | Written by a command |
|---|---|---|---|---|---|---|---|---|
| Returns close 30 days after the order | Plain | +140 -1 | +907 -0 | 4 | 23 | 1028 | 7014 |  |
|  | Trax | +91 -1 | +610 -0 | 5 | 18 | 762 | 5002 | 67 lines, 7 files |
| An optional gift message at checkout | Plain | +85 -11 | +589 -2 | 11 | 35 | 1899 | 13235 |  |
|  | Trax | +69 -5 | +542 -2 | 9 | 23 | 581 | 4201 | 341 lines, 10 files |
| A finance role that reads every order and return | Plain | +81 -11 | +474 -5 | 13 | 61 | 1893 | 12357 |  |
|  | Trax | +43 -2 | +269 -0 | 7 | 15 | 607 | 3789 | 16 lines, 3 files |
| Rename ChoosePayment to SetPayment | Plain | +18 -19 | +18 -18 | 9 | 35 | 1930 | 12835 |  |
|  | Trax | +6 -6 | +6 -6 | 4 | 22 | 526 | 3652 | 174 lines, 7 files |

## What is counted

- **Lines.** The lines the patch adds and removes by hand, per side.
- **Tokens.** The same lines, cut into tokens by draw.py's own rule, so no model's tokenizer is
  involved: a string literal on one line is one token, an identifier or a number is one, and every
  other character that is not white space is one. Comments are cut the same way. Each run of removed
  lines and the added lines after it are matched token by token (`difflib`), so renaming one word in
  a long line is one token out and one in, not the whole line twice.
- **Files touched.** The files the patch changes by hand. Generated files are left out.
- **Files to read.** A rough measure of what someone, or an agent, reads to find where the change
  goes: the touched files that existed before the change, plus the hand-written files of the same
  shop they name, as the shop was before the change. A C# file names the files that declare a type
  (`class`, `record`, `struct`, `interface`, `enum`) it mentions; a TypeScript file names its
  relative imports; a feature names the lexicons in its folder. Names are taken from the file before
  the change and from the lines the patch adds to it, so a new file counts what it refers to but not
  itself. Generated files (`machines/`, `web/src/trax/`, `tests/*/Generated/`, the EF migration,
  `*.g.cs`, `*.g.ts`) are never in the list. The list's total lines (`wc -l`) and tokens are given
  with it. It reads names, not meaning, so a common type name pulls in its file wherever it appears.
- **Written by a command.** The lines and files the Trax patch changes in generated paths. Nobody
  writes them and nobody reads them to make the change, so they are shown apart and added to neither
  side.

## Not automated yet

The other measure is to give each change request, in words, to the same model with the same
instructions against each shop, and record the tokens it reads and writes, its tool calls, the time
it takes and whether the shop's suite passes after. That needs a model API, and the test runner
refuses uploads, so it cannot call one. It has not been run.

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
