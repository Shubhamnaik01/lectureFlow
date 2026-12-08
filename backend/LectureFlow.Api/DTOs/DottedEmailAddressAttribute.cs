using System.ComponentModel.DataAnnotations;

namespace LectureFlow.Api.DTOs;

// Identity checks that an address is present; new accounts also need a usable dotted domain.
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class DottedEmailAddressAttribute : ValidationAttribute
{
    private const string LocalSymbols = "!#$%&'*+/=?^_`{|}~.-";

    public DottedEmailAddressAttribute() =>
        ErrorMessage = "Enter a valid email address with a dotted domain (for example, name@institute.edu).";

    public override bool IsValid(object? value) => value is string email && IsValidEmail(email);

    public static bool IsValidEmail(string? value)
    {
        if (value is null) return false;
        var email = value.Trim();
        if (email.Length is 0 or > 256) return false;

        var at = email.IndexOf('@');
        if (at < 1 || at != email.LastIndexOf('@')) return false;

        var local = email[..at];
        var domain = email[(at + 1)..];
        if (local.Length > 64 || domain.Length > 253 || local[0] == '.' || local[^1] == '.' || local.Contains(".."))
            return false;
        if (local.Any(character => !AsciiLetterOrDigit(character) && !LocalSymbols.Contains(character)))
            return false;

        var labels = domain.Split('.');
        if (labels.Length < 2 || labels[^1].Length < 2 || !labels[^1].Any(AsciiLetter))
            return false;

        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63 || !AsciiLetterOrDigit(label[0]) || !AsciiLetterOrDigit(label[^1]))
                return false;
            if (label.Any(character => !AsciiLetterOrDigit(character) && character != '-'))
                return false;
        }
        return true;
    }

    private static bool AsciiLetter(char character) =>
        character is >= 'A' and <= 'Z' or >= 'a' and <= 'z';

    private static bool AsciiLetterOrDigit(char character) =>
        AsciiLetter(character) || character is >= '0' and <= '9';
}
