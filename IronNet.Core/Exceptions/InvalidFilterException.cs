namespace IronNet.Core.Exceptions;

/// <summary>
/// The "filter" or "sort" query parameter could not be understood or uses a
/// field that may not be filtered/sorted (HTTP 400). The message says what
/// and where, e.g. "Unknown field 'passwordHash' at position 0".
/// </summary>
public class InvalidFilterException(string message) : SafeException(message);
