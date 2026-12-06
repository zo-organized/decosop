namespace Core.Domain.Common;

/// <summary>
/// Minimal identity base for domain entities, named as in ZO. DecoSOP's tables use integer keys
/// (SQLite AUTOINCREMENT), so the key is an int here where ZO's is a Guid.
/// </summary>
public abstract class BaseEntity
{
    /// <summary>Returns the entity's primary key value (0 until it has been saved).</summary>
    public abstract int GetId();
}
