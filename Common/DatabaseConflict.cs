using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FollowUpApi.Common;

public static class DatabaseConflict
{
    public static bool IsConcurrentWrite(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbUpdateConcurrencyException
                || current is PostgresException { SqlState: "40001" or "40P01" })
                return true;
        }
        return false;
    }
}
