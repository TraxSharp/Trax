using System.Security.Claims;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Data;

namespace ShopfrontPlain.Returns;

// Records that someone other than its owner read or moved a customer's return. The row is saved
// with the caller's next SaveChanges.
public static class ReadAudit
{
    public static void Record(
        ShopDbContext db,
        OrderReturn ret,
        ClaimsPrincipal user,
        DateTime at
    ) =>
        db.StaffReads.Add(
            new StaffRead
            {
                ReturnId = ret.Id,
                Actor = Caller.Id(user),
                At = at,
            }
        );
}
