using System;
using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain.Validation;

[AttributeUsage(AttributeTargets.Property)]
public sealed class AllowedValuesAttribute : ValidationAttribute
{
    private readonly object[] _values;
    public AllowedValuesAttribute(params object[] values) => _values = values;

    protected override ValidationResult? IsValid(object? value, ValidationContext ctx)
        => value is null
            || Array.Exists(_values, v => v.Equals(value) || v.Equals(Convert.ChangeType(value, v.GetType())))
            ? ValidationResult.Success
            : new ValidationResult($"{ctx.DisplayName} имеет недопустимое значение.",
                new[] { ctx.MemberName ?? ctx.DisplayName });
}
