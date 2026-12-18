using IronNet.Core.Exceptions;

namespace IronNet.DataExchange;

/// <summary>
/// The file as a whole cannot be imported (HTTP 400): it is not a valid
/// CSV/xlsx, is too large or has too many rows. A missing required column is
/// reported as an error on the header row.
/// Problems with single cells are reported in <see cref="ImportResult{T}.Errors"/> instead.
/// </summary>
public class ImportException(string message) : SafeException(message);
