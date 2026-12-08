namespace Retention;

public sealed class RetentionConfigurationException : Exception
{
    public RetentionConfigurationException(string message)
        : base(message)
    {
    }
}
