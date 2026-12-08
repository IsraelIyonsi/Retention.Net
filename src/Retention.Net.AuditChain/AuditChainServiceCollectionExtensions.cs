using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Retention.AuditChain;

public static class AuditChainServiceCollectionExtensions
{
    /// <summary>Registers <see cref="RetentionAuditChainSink"/> as the evidence sink. An <c>IAuditLog</c> must be registered.</summary>
    public static IServiceCollection AddRetentionAuditChainSink(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Replace(ServiceDescriptor.Singleton<IRetentionEvidenceSink, RetentionAuditChainSink>());
        return services;
    }
}
