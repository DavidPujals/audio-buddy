using NovaSetlist.Models;

namespace NovaSetlist.Services;

/// <summary>The master song list and the leader names, as one pull.</summary>
public sealed record SongList(List<Song> Songs, List<string> Leaders);

/// <summary>
/// Where the master song list lives: Nova One's song library (NovaOneService, since 1.14) or the
/// older Google Sheet (SheetService). The app reads the list from it, and writes back the song
/// details it edits (chromatic, key change) and the songs it adds.
/// </summary>
public interface ISongDatabase
{
    /// <summary>How the status line names it: "Nova One", "the sheet".</summary>
    string Name { get; }

    /// <summary>There's something to read from (a key, a spreadsheet ID).</summary>
    bool IsConfigured { get; }

    /// <summary>Edits can go up right now (Nova One: always, with a key; the sheet: signed in to Google).</summary>
    bool CanWrite { get; }

    /// <summary>What the status line says when an edit is kept locally because CanWrite is false.</summary>
    string WriteHint { get; }

    Task<SongList> FetchAsync(AppConfig config);

    /// <summary>Writes a song's Chromatic / Key Change / Key Change At; a song missing from the database is added with the key.</summary>
    Task UpdateSongExtrasAsync(AppConfig config, string name, string key, bool chromatic, string keyChangeKey, string keyChangeAt);

    /// <summary>Manual add: adds the song (name + key) if it isn't there and returns null; if it is, returns its
    /// Chromatic / Key Change / At so the row adopts them rather than overwriting another machine's details.</summary>
    Task<(bool Chromatic, string KeyChangeKey, string KeyChangeAt)?> EnsureSongAsync(AppConfig config, string name, string key);
}
