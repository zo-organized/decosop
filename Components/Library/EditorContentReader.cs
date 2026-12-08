using System.Text;
using Microsoft.JSInterop;

namespace DecoSOP.Components.Library;

/// <summary>What the editor held when Save was pressed: its HTML ("" when empty), or why it couldn't be read.</summary>
public sealed record EditorContent(string Html, string? Error)
{
    public bool Succeeded => Error is null;
}

/// <summary>What the editor says it holds before it is read.</summary>
public enum EditorContentState { Missing, Empty, Content }

/// <summary>
/// Reads the page editor's HTML for saving. The editor is asked first whether it holds anything:
/// an empty editor can't send its content as a stream (Blazor refuses a zero-length stream, and
/// fails on none at all), so an empty editor is read as an empty body without one. An editor that
/// can't be read gives a message for the page instead of an exception, so nothing typed is lost
/// from the screen. An editor that isn't there (not loaded yet, or its script failed) is never read
/// as empty, so Save can't write an empty body over a page.
/// </summary>
public sealed class EditorContentReader(IJSRuntime js)
{
    public const string EditorMissing = "The editor isn't ready, so nothing was saved. Wait for it to load and press Save again; if it doesn't load, copy your text out and reload the page.";

    public const string ReadFailed = "The page's text could not be read from the editor, so nothing was saved. Try Save again; if it keeps failing, copy your text out before leaving.";

    public async Task<EditorContent> ReadAsync(string hostId, long maxBytes, CancellationToken ct = default)
    {
        try
        {
            switch (ParseState(await js.InvokeAsync<string?>("onlineEditor.contentState", ct, hostId)))
            {
                case EditorContentState.Missing: return new EditorContent("", EditorMissing);
                case EditorContentState.Empty: return new EditorContent("", null);
            }
            var streamRef = await js.InvokeAsync<IJSStreamReference>("onlineEditor.getContent", ct, hostId);
            await using (streamRef)
            {
                await using var stream = await streamRef.OpenReadStreamAsync(maxBytes, ct);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                return new EditorContent(await reader.ReadToEndAsync(ct), null);
            }
        }
        catch (JSException ex)
        {
            return new EditorContent("", $"{ReadFailed} ({ex.Message})");
        }
    }

    /// <summary>Only "empty" and "content" are trusted; anything else (null, unknown) is a missing editor.</summary>
    public static EditorContentState ParseState(string? state) => state switch
    {
        "empty" => EditorContentState.Empty,
        "content" => EditorContentState.Content,
        _ => EditorContentState.Missing,
    };
}
