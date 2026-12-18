namespace IronNet.Core.Exceptions;

/// <summary>
/// An uploaded file was rejected by IStorageService: it is larger than the
/// configured limit or its extension is not allowed.
/// </summary>
public class FileValidationException : SafeException
{
    public FileValidationException(string message) : base(message) { }
}
