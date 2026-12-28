---
title: With Trax and without
description: "The book's shop written twice, with Trax and in plain ASP.NET Core: the lines each side takes, what four changes cost, and how every number is counted."
type: explanation
area: general
nav_order: 3
---

# With Trax and without

The book's shop is written twice, with the same behaviour and the same tests:

- [With Trax](https://github.com/TraxSharp/Trax/tree/main/Trax.Samples/book/Shopfront), the project
  [the book](/docs/book) builds.
- [By hand in plain ASP.NET Core](https://github.com/TraxSharp/Trax/tree/main/Trax.Samples/book/ShopfrontPlain):
  controllers, EF Core, hand-written state checks and a hand-written client.

CI builds and tests both. Counted with `wc -l`, feature by feature, the plain shop takes 9358 lines
and the Trax shop 5022. The files a Trax command writes (the TypeScript client, its schema, the tests'
C# client and the migration) are counted on neither side. [The docs home](/docs) shows both figures.

## Four changes, made to both

The same four changes were made to both shops, each from the same starting point, and saved as
[patches](https://github.com/TraxSharp/Trax/tree/main/Trax.Docs/tools/figures/changes): a 30-day
return window, an optional gift message at checkout, a finance role that reads every order and
return, and renaming the `ChoosePayment` move to `SetPayment`.

Lines are one measure. The same patches also give the tokens each side changes, cut by a fixed rule
rather than any model's tokenizer, and the files someone has to read to find where the change goes:
the files touched and the hand-written files they name, as the shop was before the change. What a
command writes for Trax is shown apart and counted on neither side.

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

[The patches' README](https://github.com/TraxSharp/Trax/tree/main/Trax.Docs/tools/figures/changes)
says exactly how each number is counted, what is not measured yet, and how each side made each
change.
