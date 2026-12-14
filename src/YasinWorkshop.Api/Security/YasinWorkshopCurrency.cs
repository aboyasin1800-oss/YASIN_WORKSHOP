namespace YasinWorkshop.Api.Security;

public static class YasinWorkshopCurrency
{
    public const string Code = "YER";
    public const string DisplayName = "ريال يمني";

    public static string Normalize(string? value)
    {
        var normalized = value?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return Code;
        }

        return normalized switch
        {
            "SAR" => Code,
            "YER" => Code,
            "ريال يمني" => Code,
            _ => Code,
        };
    }

    public static string ToDisplay(string? value)
    {
        return DisplayName;
    }
}
