namespace ShopfrontPlain.Failures;

// Whether running the same work again could help.
public enum FailureClass
{
    Permanent = 0,
    Transient = 1,
    Conflict = 2,
}
