using System.Globalization;
using System.Numerics;
using NuGet.Versioning;

namespace MatroskaBatchFlow.Core.Models;

internal static class SemVerComparer
{
    public static int Compare(NuGetVersion left, NuGetVersion right)
    {
        var comparison = left.Version.Major.CompareTo(right.Version.Major);
        if (comparison != 0)
        {
            return comparison;
        }

        comparison = left.Version.Minor.CompareTo(right.Version.Minor);
        if (comparison != 0)
        {
            return comparison;
        }

        comparison = left.Version.Build.CompareTo(right.Version.Build);
        if (comparison != 0)
        {
            return comparison;
        }

        var leftIdentifiers = left.ReleaseLabels.ToArray();
        var rightIdentifiers = right.ReleaseLabels.ToArray();
        if (leftIdentifiers.Length == 0)
        {
            return rightIdentifiers.Length == 0 ? 0 : 1;
        }

        if (rightIdentifiers.Length == 0)
        {
            return -1;
        }

        var identifierCount = Math.Min(leftIdentifiers.Length, rightIdentifiers.Length);
        for (var index = 0; index < identifierCount; index++)
        {
            var leftIdentifier = leftIdentifiers[index];
            var rightIdentifier = rightIdentifiers[index];
            var leftNumeric = IsNumericIdentifier(leftIdentifier);
            var rightNumeric = IsNumericIdentifier(rightIdentifier);
            if (leftNumeric && rightNumeric)
            {
                comparison = BigInteger.Parse(leftIdentifier, CultureInfo.InvariantCulture)
                    .CompareTo(BigInteger.Parse(rightIdentifier, CultureInfo.InvariantCulture));
            }
            else if (leftNumeric != rightNumeric)
            {
                comparison = leftNumeric ? -1 : 1;
            }
            else
            {
                comparison = string.CompareOrdinal(leftIdentifier, rightIdentifier);
            }

            if (comparison != 0)
            {
                return comparison;
            }
        }

        return leftIdentifiers.Length.CompareTo(rightIdentifiers.Length);
    }

    public static string GetPrecedenceKey(NuGetVersion version)
    {
        var baseVersion = $"{version.Version.Major}.{version.Version.Minor}.{version.Version.Build}";
        return version.ReleaseLabels.Any()
            ? $"{baseVersion}-{string.Join('.', version.ReleaseLabels)}"
            : baseVersion;
    }

    private static bool IsNumericIdentifier(string identifier) => identifier.All(char.IsAsciiDigit);
}
