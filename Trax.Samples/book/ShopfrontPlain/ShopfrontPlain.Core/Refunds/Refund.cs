namespace ShopfrontPlain.Refunds;

// An accepted return's refund: what it was given, the answers and the refund as each is had, and
// when the worker tries it next.
public sealed class Refund
{
    public Guid ReturnId { get; set; }
    public Guid OrderId { get; set; }
    public required string CustomerId { get; set; }
    public required string Reason { get; set; }
    public decimal Paid { get; set; }
    public required string TransactionId { get; set; }
    public RefundState State { get; set; }
    public WhatWentWrong? Fault { get; set; }
    public double? PayNow { get; set; }
    public decimal? Amount { get; set; }
    public bool? Refunded { get; set; }
    public string? RefundId { get; set; }
    public int Failures { get; set; }
    public DateTime? NextTryAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
