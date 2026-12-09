using Microsoft.EntityFrameworkCore.Metadata.Builders;
using System.Linq.Expressions;
using System.Reflection;
using Restaurant.Domain;

namespace Restaurant.Infrastructure.Persistence.Helpers;

public readonly record struct EnumColumn(string Column, string CheckName, string CheckSql);

// Единый источник истины для enum-колонок: читает [DbCode] из Domain
// и строит ValueConverter + выражение для CHECK. Enum и ограничение не разъедутся
public static class EnumMapping
{
    public static string GetCode<TEnum>(TEnum value) where TEnum : struct, Enum
    {
        var field = typeof(TEnum).GetField(value.ToString())
            ?? throw new InvalidOperationException($"Unknown member {value} on enum {typeof(TEnum)}.");
        return field.GetCustomAttribute<DbCodeAttribute>()?.Code
            ?? throw new InvalidOperationException($"Enum member {typeof(TEnum)}.{value} has no [DbCode].");
    }

    public static IReadOnlyDictionary<string, TEnum> ByCode<TEnum>() where TEnum : struct, Enum
        => Enum.GetValues<TEnum>().ToDictionary(GetCode);

    public static EnumColumn HasEnumColumn<TEntity, TEnum>(
        this EntityTypeBuilder<TEntity> eb,
        Expression<Func<TEntity, TEnum>> property,
        string tableName,
        int maxLength = 32)
        where TEntity : class
        where TEnum : struct, Enum
    {
        var memberName = ((MemberExpression)property.Body).Member.Name;
        var byCode = ByCode<TEnum>();

        var pb = eb.Property(property);
        pb.HasConversion(v => GetCode(v), v => byCode[v]);
        pb.HasMaxLength(maxLength);
        pb.IsRequired();

        var codes = string.Join(", ", byCode.Keys.Select(c => $"'{c}'"));
        return new EnumColumn(
            Column: memberName,
            CheckName: $"ck_{tableName}_{memberName}",
            CheckSql: $"\"{memberName}\" IN ({codes})");
    }
}