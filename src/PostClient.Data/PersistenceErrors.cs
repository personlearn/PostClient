using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace PostClient.Data;

public static class PersistenceErrors
{
    public static bool IsConstraintViolation(Exception error) =>
        ProviderError(error) is { SqliteErrorCode: 19 };

    public static bool IsUniqueViolation(Exception error) =>
        ProviderError(error) is { SqliteExtendedErrorCode: 1555 or 2067 };

    private static SqliteException? ProviderError(Exception error) =>
        error as SqliteException ?? (error as DbUpdateException)?.InnerException as SqliteException;
}
