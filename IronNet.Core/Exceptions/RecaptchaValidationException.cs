namespace IronNet.Core.Exceptions;

public class RecaptchaValidationException : SafeException
{
    public RecaptchaValidationException(string message) : base(message)
    {
    }
}