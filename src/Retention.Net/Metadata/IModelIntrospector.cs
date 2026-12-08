using Microsoft.EntityFrameworkCore.Metadata;

namespace Retention.Metadata;

internal interface IModelIntrospector
{
    RetentionModel BuildRetentionModel(IModel model, RetentionModel declared);
}
