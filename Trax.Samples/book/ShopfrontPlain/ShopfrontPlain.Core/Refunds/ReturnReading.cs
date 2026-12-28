namespace ShopfrontPlain.Refunds;

// The reader's two answers: what went wrong, and how sure it is that the refund can be paid
// without a person checking it.
public sealed record ReturnReading(WhatWentWrong Fault, double PayNow);
