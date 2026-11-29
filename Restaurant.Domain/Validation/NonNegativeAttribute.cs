using System;
using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain.Validation;

[AttributeUsage(AttributeTargets.Property)]
public sealed class NonNegativeAttribute : ValidationAttribute
{
    protected override ValidationResult? IsValid(object? value, ValidationContext ctx)
        => value is null || Convert.ToDecimal(value) >= 0
            ? ValidationResult.Success
            : new ValidationResult($"{ctx.DisplayName} должно быть >= 0.",
                new[] { ctx.MemberName ?? ctx.DisplayName });
}
