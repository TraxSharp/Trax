namespace ShopfrontPlain.Http;

// The refusals the API answers with, with the codes and messages the Trax side gives.
public static class Problems
{
    public static IResult Forbidden() => Make(403, "FORBIDDEN", "You may not do this.");

    public static IResult CannotStart() => Make(403, "FORBIDDEN", "You may not start this.");

    public static IResult NotFound() => Make(404, "NOT_FOUND", "No draft with that id.");

    public static IResult InvalidInput(string message) => Make(400, "INVALID_INPUT", message);

    public static IResult NoTransition(string from, string move) =>
        Make(409, "NO_TRANSITION", $"No transition from '{from}' on '{move}'.");

    public static IResult Conflict() =>
        Make(409, "CONFLICT", "The draft changed elsewhere; reload and retry.");

    public static IResult GuardFailed(string message) => Make(422, "GUARD_FAILED", message);

    // Staff asked for something the thing's state does not allow.
    public static IResult Refused(string code, string message) => Make(409, code, message);

    public static IResult PersistedOperationRequired() =>
        Make(
            400,
            "PERSISTED_OPERATION_REQUIRED",
            "Only persisted operations are accepted on this server."
        );

    // A train's refusal, with its message for the customer.
    public static IResult TrainError(string message) => Make(422, "TRAIN_ERROR", message);

    // Any other failure, whose message is not the customer's to read.
    public static IResult TrainFailed() => Make(500, "TRAIN_ERROR", "The train failed.");

    private static IResult Make(int status, string code, string message) =>
        Results.Json(new Problem(code, message), statusCode: status);
}
