using PhoneNumbers;

namespace FollowUpApi.Common;

public sealed record PhoneIdentity(string Raw, string Region, string? Canonical)
{
    public static string DefaultRegion(IConfiguration configuration) =>
        (configuration["Phones:DefaultRegion"] ?? "IN").Trim().ToUpperInvariant();

    public static PhoneIdentity Parse(string? raw, string region)
    {
        var value = raw ?? "";
        var util = PhoneNumberUtil.GetInstance();
        if (!util.GetSupportedRegions().Contains(region)) throw new InvalidOperationException("Phones:DefaultRegion must be a supported ISO country code (for example IN).");
        if (value.Length is 0 or > 80 || value.Any(c => !(char.IsAsciiDigit(c) || " +()-./".Contains(c))))
            return new(value, region, null);
        try
        {
            var number = util.Parse(value, region);
            return new(value, region, util.IsValidNumber(number) && !number.HasExtension
                ? util.Format(number, PhoneNumberFormat.E164) : null);
        }
        catch (NumberParseException) { return new(value, region, null); }
    }
}
