using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using NovaSetlist.Models;

namespace NovaSetlist.Services;

/// <summary>
/// Nova One's song library as the master song list (since 1.14): one.novachurch.com's /api/audio-buddy/…, signed in
/// with a key a portal admin made in Nova One's Settings → Audio Buddy (NovaOneKeyStore). Reads every song with the
/// details Audio Buddy works with and the leader names; writes back chromatic / key-change edits and manual adds.
/// </summary>
public sealed class NovaOneService : ISongDatabase
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly JsonSerializerOptions JsonOut = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly AppConfig _config;
    private readonly Func<string> _key;

    /// <param name="key">Where the key comes from; the stored one by default (a key typed into Settings before it's saved
    /// can be tried first).</param>
    public NovaOneService(AppConfig config, Func<string>? key = null)
    {
        _config = config;
        _key = key ?? (() => NovaOneKeyStore.Key);
    }

    public string Name => "Nova One";
    public bool IsConfigured => _key().Length > 0;
    public bool CanWrite => IsConfigured;
    public string WriteHint => "Song details kept locally — set the Nova One key in Settings → Database to sync them";

    /// <summary>The name Nova One gave this PC's key ("City FOH"), from the last pull; "" until then.</summary>
    public string KeyName { get; private set; } = "";

    private string BaseUrl => (string.IsNullOrWhiteSpace(_config.NovaOneUrl) ? AppConfig.DefaultNovaOneUrl : _config.NovaOneUrl).Trim().TrimEnd('/');

    public async Task<SongList> FetchAsync(AppConfig config)
    {
        using var doc = await SendAsync(HttpMethod.Get, "/api/audio-buddy/songs", null);
        var data = doc.RootElement.GetProperty("data");
        var songs = new List<Song>();
        foreach (var s in data.GetProperty("songs").EnumerateArray())
            songs.Add(ReadSong(s));
        var leaders = new List<string>();
        if (data.TryGetProperty("leaders", out var ls))
            foreach (var l in ls.EnumerateArray())
                if (l.GetString() is { Length: > 0 } name) leaders.Add(name);
        if (data.TryGetProperty("key", out var k) && k.TryGetProperty("name", out var kn))
            KeyName = kn.GetString() ?? "";
        return new SongList(songs, leaders);
    }

    public async Task UpdateSongExtrasAsync(AppConfig config, string name, string key, bool chromatic, string keyChangeKey, string keyChangeAt)
    {
        using var _ = await SendAsync(HttpMethod.Put, "/api/audio-buddy/songs/details", new
        {
            name, key, chromatic,
            key_change_key = keyChangeKey,
            key_change_at = keyChangeAt,
        });
    }

    public async Task<(bool Chromatic, string KeyChangeKey, string KeyChangeAt)?> EnsureSongAsync(AppConfig config, string name, string key)
    {
        using var doc = await SendAsync(HttpMethod.Post, "/api/audio-buddy/songs", new { name, key });
        var data = doc.RootElement.GetProperty("data");
        if (data.TryGetProperty("created", out var c) && c.GetBoolean())
            return null;
        var song = ReadSong(data.GetProperty("song"));
        return (song.Chromatic, song.KeyChangeKey, song.KeyChangeAt);
    }

    public sealed record ImportResult(int Added, int Updated, int Unchanged, int LeadersAdded, int Songs);

    /// <summary>Copies the whole list over once (the sheet's, on the way to Nova One): songs Nova One doesn't have are
    /// added, those it has get only the details they lacked, the leaders join its list.</summary>
    public async Task<ImportResult> ImportAsync(IReadOnlyList<Song> songs, IReadOnlyList<string> leaders)
    {
        var body = new
        {
            songs = songs.Select(s => new
            {
                name = s.Name,
                default_key = s.DefaultKey,
                length = s.Length,
                bpm = s.Bpm,
                chromatic = s.Chromatic,
                key_change_key = s.KeyChangeKey,
                key_change_at = s.KeyChangeAt,
            }).ToList(),
            leaders = leaders.ToList(),
        };
        using var doc = await SendAsync(HttpMethod.Post, "/api/audio-buddy/import", body);
        var d = doc.RootElement.GetProperty("data");
        return new ImportResult(Int(d, "added"), Int(d, "updated"), Int(d, "unchanged"), Int(d, "leaders_added"), Int(d, "songs"));
    }

    // ---------- the wire ----------

    private static Song ReadSong(JsonElement s) => new()
    {
        Name = Str(s, "name"),
        DefaultKey = Music.Keys.Normalize(Str(s, "default_key")),
        Length = Seconds(s, "length_s"),
        Bpm = Bpm(s),
        Chromatic = s.TryGetProperty("chromatic", out var c) && c.ValueKind == JsonValueKind.True,
        KeyChangeKey = Music.Keys.Normalize(Str(s, "key_change_key")),
        KeyChangeAt = Seconds(s, "key_change_at_s"),
    };

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;

    /// <summary>A number of seconds → "m:ss" as the sheet wrote it (SongLength parses it back); null → "".</summary>
    private static string Seconds(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? Music.SongLength.Format(v.GetDouble()) : "";

    /// <summary>72 → "72", 72.5 → "72.5", null → "".</summary>
    private static string Bpm(JsonElement e) =>
        e.TryGetProperty("bpm", out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetDouble().ToString("0.##", CultureInfo.InvariantCulture)
            : "";

    /// <summary>Sends with the key. A reply Nova One meant (401 wrong key, 404 feature off, 400 refused) throws
    /// InvalidOperationException with its message, so the edit is parked rather than retried; anything else
    /// (no internet, 5xx, maintenance) throws HttpRequestException, so it's retried later.</summary>
    private async Task<JsonDocument> SendAsync(HttpMethod method, string path, object? body)
    {
        var key = _key();
        if (key.Length == 0)
            throw new InvalidOperationException("No Nova One key set — open Settings → Database and paste the key from Nova One's Settings → Audio Buddy.");

        using var request = new HttpRequestMessage(method, BaseUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body, JsonOut), Encoding.UTF8, "application/json");

        using var response = await Http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        if (response.IsSuccessStatusCode)
        {
            try { return JsonDocument.Parse(text); }
            catch (JsonException) { throw new HttpRequestException("Nova One didn't answer with JSON — try again later."); }
        }

        var detail = "";
        try
        {
            using var err = JsonDocument.Parse(text);
            if (err.RootElement.TryGetProperty("error", out var msg)) detail = msg.GetString() ?? "";
        }
        catch (JsonException)
        {
            // not JSON — the status alone will have to do
        }
        switch (response.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
                throw new InvalidOperationException(detail.Length > 0 ? detail : "Nova One doesn't know this key — make a new one in its Settings → Audio Buddy.");
            case HttpStatusCode.NotFound:
                throw new InvalidOperationException("Nova One's Audio Buddy feature is switched off (Developer → Features), so the song library can't be reached.");
            case HttpStatusCode.BadRequest:
            case HttpStatusCode.Forbidden:
                throw new InvalidOperationException(detail.Length > 0 ? $"Nova One refused it: {detail}" : $"Nova One refused it ({(int)response.StatusCode}).");
            case HttpStatusCode.ServiceUnavailable:
                throw new HttpRequestException(detail.Length > 0 ? detail : "Nova One is down for maintenance — try again soon.");
            default:
                throw new HttpRequestException($"Nova One said {(int)response.StatusCode}{(detail.Length > 0 ? ": " + detail : "")}");
        }
    }
}
