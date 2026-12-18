using System.ComponentModel;
using Trax.Core.Decisions;

namespace Shopfront.Trains.RefundReturn.Models;

[Asks("Why is the customer sending this order back?")]
public enum WhatWentWrong
{
    [Description("It arrived broken, late or not as ordered.")]
    OurMistake,

    [Description("It arrived as ordered and the customer no longer wants it.")]
    ChangedMind,
}
