using System.Text.Json;

namespace Mordor.Core;

/// <summary>
/// The options the saves are written with: indented, as they always have been on the PC. One
/// instance each, so System.Text.Json keeps what it has worked out about each saved type; a new
/// options object for every save threw that away and worked it all out again, which in a browser
/// page made each save of a large dungeon.json a visible stall. What is written is the same.
/// </summary>
public static class SaveJson
{
    private static readonly JsonSerializerOptions IndentedOptions = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions CompactOptions = new();

    /// <summary>
    /// Set by the browser page only: saves written without the indentation, which is a good part of
    /// the work in a page. Every reader takes either; the PC keeps writing them indented.
    /// </summary>
    public static bool Compact { get; set; }

    public static JsonSerializerOptions Options => Compact ? CompactOptions : IndentedOptions;
}
