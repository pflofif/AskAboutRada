using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

namespace Rada.Data;

/// <summary>
/// Names columns and constraints the way PostgreSQL names them when SQL leaves them out, as the schema before EF Core
/// did: columns in snake_case, <c>{table}_pkey</c>, <c>{table}_{columns}_key</c> for a unique constraint,
/// <c>{table}_{columns}_fkey</c>. Indexes are named in the configurations. A name given there wins.
/// </summary>
public sealed class PostgresNamesConvention : IModelFinalizingConvention
{
    public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
    {
        foreach (var entity in modelBuilder.Metadata.GetEntityTypes())
        {
            if (entity.GetTableName() is not { } table)
            {
                continue;
            }

            foreach (var property in entity.GetDeclaredProperties())
            {
                property.Builder.HasColumnName(DbCodes.SnakeCase(property.Name));
            }

            foreach (var key in entity.GetDeclaredKeys())
            {
                key.Builder.HasName(key.IsPrimaryKey() ? $"{table}_pkey" : $"{table}_{Columns(key.Properties)}_key");
            }

            foreach (var foreignKey in entity.GetDeclaredForeignKeys())
            {
                foreignKey.Builder.HasConstraintName($"{table}_{Columns(foreignKey.Properties)}_fkey");
            }
        }
    }

    private static string Columns(IEnumerable<IConventionProperty> properties) =>
        string.Join('_', properties.Select(p => p.GetColumnName()));
}
