using System.Text;
using Microsoft.JSInterop;

namespace DecoSOP.Components.Library;

/// <summary>What the editor held when Save was pressed: its HTML ("" when empty), or why it couldn't be read.</summary>
public sealed record EditorContent(string Html, string? Error)
{
    public bool Succeeded => Error is null;
}

/// <summary>
/// Reads the page editor's HTML for saving. The editor is asked first whether it holds anything:
/// an empty editor can't send its content as a stream (Blazor refuses a zero-length stream, and
/// fails on none at all), so an empty editor is read as an empty body without one. An editor that
/// can't be read gives a message for the page instead of an exception, so nothing typed is lost
/// from the screen.
/// </summary>
public sealed class EditorContentReader(IJSRuntime js)
{
    public const string ReadFailed = "The page's text could not be read from the editor, so nothing was saved. Try Save again; if it keeps failing, copy your text out before leaving.";

    public async Task<EditorContent> ReadAsync(string hostId, long maxBytes, CancellationToken ct = default)
    {
        try
        {
            if (!await js.InvokeAsync<bool>("onlineEditor.hasContent", ct, hostId))
                return new EditorContent("", null);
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
}
