using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Kododo.RunWay.EntityFramework;

// SQL Server rejects a command on a connection with a pending transaction unless the command carries it, and EF Core
// only sets the transactions it started itself.
internal sealed class AmbientTransactionInterceptor(Func<DbTransaction?> ambient) : DbCommandInterceptor
{
    public override DbCommand CommandInitialized(CommandEndEventData eventData, DbCommand result)
    {
        if (result.Transaction == null && ambient() is { } transaction && transaction.Connection == result.Connection)
            result.Transaction = transaction;
        return result;
    }
}
