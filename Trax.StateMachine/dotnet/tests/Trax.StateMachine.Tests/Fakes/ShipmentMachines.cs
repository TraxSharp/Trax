using System.Text.Json.Nodes;
using static Trax.StateMachine.Rules;

namespace Trax.StateMachine.Tests.Fakes;

/// <summary>
/// An order that spawns its parcel when it ships and moves when the parcel ends, and the parcel, written in C#. The
/// lexicon in <c>SpawnLexiconTests</c> says the same, and both derive the same IR.
/// </summary>
public static class ShipmentMachines
{
    public enum OrderState
    {
        Placed,
        Shipping,
        Delivered,
        Missing,
    }

    public enum OrderTrigger
    {
        Ship,
    }

    public enum ParcelState
    {
        Packed,
        Arrived,
        Lost,
    }

    public enum ParcelTrigger
    {
        Send,
    }

    public sealed record OrderContext
    {
        public Guid? ParcelId { get; init; }
    }

    /// <summary>What the order reads of the parcel when it ends: nothing.</summary>
    public sealed record ParcelResult;

    /// <summary>The parcel machine's class, as <c>Spawns</c> names it.</summary>
    public sealed class Parcel;

    public static BuiltMachine<OrderState, OrderTrigger> Order()
    {
        var m = new MachineBuilder<OrderState, OrderTrigger>();
        m.Id("order")
            .Version(1)
            .StartsAt(OrderState.Placed, () => new JsonObject { ["parcelId"] = null })
            .Context<OrderContext>();
        m.In(OrderState.Placed).On(OrderTrigger.Ship).Reduce(Keep()).To(OrderState.Shipping);
        m.In(OrderState.Shipping)
            .Spawns<Parcel, OrderContext, ParcelResult>(c => c.ParcelId)
            .OnDone(OrderState.Delivered)
            .OnFailed(OrderState.Missing)
            .OnCancelled(OrderState.Missing);
        return m.Build();
    }

    public static BuiltMachine<ParcelState, ParcelTrigger> ParcelMachine()
    {
        var m = new MachineBuilder<ParcelState, ParcelTrigger>();
        m.Id("parcel").Version(1).StartsAt(ParcelState.Packed, () => new JsonObject());
        m.In(ParcelState.Packed)
            .Context()
            .On(ParcelTrigger.Send)
            .Reduce(Keep())
            .To(ParcelState.Arrived);
        m.In(ParcelState.Arrived).Context().Ends();
        m.In(ParcelState.Lost).Context().Fails();
        return m.Build();
    }
}
