using System;
using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain.Validation;

[AttributeUsage(AttributeTargets.Property)]
public sealed class ComparePropertyAttribute : ValidationAttribute
{
    public string OtherProperty { get; }
    public Comparison Operator { get; }

    public ComparePropertyAttribute(string otherProperty, Comparison op)
    {
        OtherProperty = otherProperty;
        Operator = op;
    }

    protected override ValidationResult? IsValid(object? value, ValidationContext ctx)
    {
        if (value is null) return ValidationResult.Success;
        var other = ctx.ObjectInstance.GetType().GetProperty(OtherProperty)?.GetValue(ctx.ObjectInstance);
        if (other is null) return ValidationResult.Success;
        var cmp = ((IComparable)value).CompareTo(other);
        var ok = Operator == Comparison.GreaterThanOrEqual ? cmp >= 0 : cmp <= 0;
        return ok ? ValidationResult.Success
            : new ValidationResult(
                $"{ctx.DisplayName} должно быть {(Operator == Comparison.GreaterThanOrEqual ? ">=" : "<=")} {OtherProperty}.",
                new[] { ctx.MemberName ?? ctx.DisplayName });
    }
}
