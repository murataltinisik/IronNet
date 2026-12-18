namespace IronNet.DataExchange.Internal;

/// <summary>Which limit an import ran into; turned into a translated ImportException by the importer.</summary>
internal enum ImportLimit { InvalidFile, FileSize, CellLength, TooManyRows }

/// <summary>Raised by the readers, which have no access to translations.</summary>
internal sealed class ImportLimitException(ImportLimit limit) : Exception(limit.ToString())
{
    public ImportLimit Limit { get; } = limit;
}
