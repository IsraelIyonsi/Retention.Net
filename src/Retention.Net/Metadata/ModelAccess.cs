using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Retention.Metadata;

internal static class ModelAccess
{
    public static IModel DesignTimeModel(DbContext context) => context.GetService<IDesignTimeModel>().Model;
}
