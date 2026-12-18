-- A refund per accepted return. The row is the worker's job and its progress at once: the answers,
-- then the refund, are written as each is had, so a retry carries on from them.
CREATE TABLE shop."Refunds" (
    "ReturnId"      uuid          PRIMARY KEY REFERENCES shop."OrderReturns" ("Id") ON DELETE CASCADE,
    "OrderId"       uuid          NOT NULL,
    "CustomerId"    text          NOT NULL,
    "Reason"        text          NOT NULL,
    "Paid"          numeric(10,2) NOT NULL,
    "TransactionId" text          NOT NULL,
    "State"         text          NOT NULL CHECK ("State" IN ('Waiting', 'Done', 'Failed')),
    "Fault"         text          NULL CHECK ("Fault" IN ('OurMistake', 'ChangedMind')),
    "PayNow"        double precision NULL,
    "Amount"        numeric(10,2) NULL,
    "Refunded"      boolean       NULL,
    "RefundId"      text          NULL,
    "Failures"      integer       NOT NULL DEFAULT 0,
    "NextTryAt"     timestamptz   NULL,
    "CreatedAt"     timestamptz   NOT NULL
);
-- The worker's claim scans waiting refunds only.
CREATE INDEX "IX_Refunds_Waiting" ON shop."Refunds" ("NextTryAt") WHERE "State" = 'Waiting';
