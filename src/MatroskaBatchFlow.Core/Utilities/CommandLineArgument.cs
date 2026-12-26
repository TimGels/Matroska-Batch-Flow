using System.Text;

namespace MatroskaBatchFlow.Core.Utilities;

/// <summary>
/// Formats text for a command line that is passed to a process as a single string.
/// </summary>
internal static class CommandLineArgument
{
    /// <summary>
    /// Puts text between quotes and escapes it, so the started program receives it unchanged.
    /// </summary>
    /// <remarks>
    /// Follows the quoting rules of Windows programs. .NET splits the string by the same rules on Linux and macOS.
    /// </remarks>
    /// <param name="value">The text to pass, such as a title, track name or file path.</param>
    /// <returns>The quoted and escaped text.</returns>
    public static string Quote(string value)
    {
        var quoted = new StringBuilder("\"", value.Length + 2);
        var backslashes = 0;

        foreach (var character in value)
        {
            if (character == '"')
            {
                // Backslashes are only special before a quote, so double those and escape the quote itself.
                quoted.Append('\\', backslashes + 1);
            }

            quoted.Append(character);
            backslashes = character == '\\' ? backslashes + 1 : 0;
        }

        // Without doubling, backslashes at the end would escape the closing quote.
        return quoted.Append('\\', backslashes).Append('"').ToString();
    }
}
