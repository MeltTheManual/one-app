using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OneApp;

/// <summary>One lyric line. Time is null for lyrics that have no timing.</summary>
internal sealed record LyricLine(TimeSpan? Time, string Text);

/// <summary>Lyrics to show. IsRomanized: One App wrote Hindi or Gurmukhi script in Roman letters.</summary>
internal sealed record LyricsResult(IReadOnlyList<LyricLine> Lines, bool IsSynced, bool IsInstrumental, bool IsRomanized = false)
{
    /// <summary>The script that most of the lyrics use.</summary>
    public LyricsScript Script => LyricsScripts.Dominant(Lines.Select(line => line.Text));

    public bool IsRightToLeft => LyricsScripts.IsRightToLeft(Script);

    /// <summary>The index of the line sung at this position, or -1 before the first line.</summary>
    public int LineIndexAt(TimeSpan position)
    {
        if (!IsSynced) return -1;
        int low = 0, high = Lines.Count - 1, found = -1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (Lines[middle].Time <= position) { found = middle; low = middle + 1; }
            else high = middle - 1;
        }
        return found;
    }
}

internal enum LyricsLookupStatus { Found, NotFound, Failed }

internal sealed record LyricsLookup(LyricsLookupStatus Status, LyricsResult? Lyrics = null, TimeSpan? RetryAfter = null);

/// <summary>One LRCLIB search result: its title, its distance from the song length, and its lyrics.</summary>
internal sealed record LyricsCandidate(string Title, double Gap, LyricsLookup Lookup);

/// <summary>The song that plays in the Spotify page, read by <see cref="NowPlaying.Script"/>.</summary>
internal sealed record NowPlaying(string Title, string Artist, string Album, double? Position, double? Duration, bool IsPlaying)
{
    public bool HasSong => !string.IsNullOrWhiteSpace(Title);
    public string TrackKey => $"{Title.Trim()}\n{Artist.Trim()}";

    // Runs in Spotify's page before the page's own scripts. It only remembers the media elements
    // that play and the last position Spotify reports to Windows; it changes nothing. A muted
    // element is a moving picture, not the song.
    public const string HookScript = """
        (() => {
            if (window.top !== window || window.__oneAppLyricsHook) return;
            let media = null;
            let position = null;
            const played = new Set();
            try {
                const play = HTMLMediaElement.prototype.play;
                HTMLMediaElement.prototype.play = function () {
                    if (!this.muted || (this instanceof HTMLAudioElement && (!media || media.paused))) media = this;
                    played.forEach((element) => { if (element.paused) played.delete(element); });
                    played.add(this);
                    return play.apply(this, arguments);
                };
            } catch (e) { }
            try {
                const proto = window.MediaSession && MediaSession.prototype;
                const setPositionState = proto && proto.setPositionState;
                if (setPositionState) {
                    proto.setPositionState = function (state) {
                        position = state && isFinite(state.duration)
                            ? { duration: state.duration, position: state.position || 0, rate: state.playbackRate || 1, at: performance.now() }
                            : null;
                        return setPositionState.apply(this, arguments);
                    };
                }
            } catch (e) { }
            try {
                Object.defineProperty(window, '__oneAppLyricsHook', {
                    value: Object.freeze({ media: () => media, position: () => position, playing: () => Array.from(played) }),
                });
            } catch (e) { }
        })();
        """;

    // Reads the song and the playback time. The best source comes first: the playing media
    // element, then the position Spotify reports to Windows, then the time shown in the player bar.
    public const string Script = """
        (() => {
            const hook = window.__oneAppLyricsHook;
            const text = (selector) => {
                const element = document.querySelector(selector);
                return element ? (element.textContent || '').trim() : '';
            };
            const clock = (value) => {
                if (!value) return null;
                const parts = value.replace('-', '').split(':').map(Number);
                if (!parts.length || parts.some((part) => !isFinite(part))) return null;
                return parts.reduce((total, part) => total * 60 + part, 0);
            };
            const meta = navigator.mediaSession && navigator.mediaSession.metadata;
            const title = (meta && meta.title) || text('[data-testid="context-item-info-title"]');
            const artist = (meta && meta.artist) || text('[data-testid="context-item-info-subtitles"]');
            const album = (meta && meta.album) || '';
            let media = hook ? hook.media() : null;
            if (!media || media.paused) {
                const found = Array.from(document.querySelectorAll('video, audio'));
                const live = found.find((element) => !element.paused && !element.muted) || (!media && found.find((element) => !element.paused));
                if (live) media = live;
                else if (!media && found.length) media = found[0];
            }
            let position = null;
            let duration = null;
            let playing = false;
            const state = hook ? hook.position() : null;
            if (media && isFinite(media.duration) && media.duration > 0) {
                position = media.currentTime;
                duration = media.duration;
                playing = !media.paused && !media.ended;
            } else if (state && state.duration > 0) {
                playing = navigator.mediaSession.playbackState === 'playing';
                position = state.position + (playing ? (performance.now() - state.at) / 1000 * state.rate : 0);
                duration = state.duration;
            } else {
                position = clock(text('[data-testid="playback-position"]'));
                const length = text('[data-testid="playback-duration"]');
                duration = clock(length);
                // The bar can show the time that is left, such as "-2:49", instead of the length.
                if (length.startsWith('-')) duration = position === null || duration === null ? null : position + duration;
                const button = document.querySelector('[data-testid="control-button-playpause"]');
                playing = !!button && /pause/i.test(button.getAttribute('aria-label') || '');
            }
            return { title: title || '', artist: artist || '', album: album, position: position, duration: duration, playing: playing };
        })();
        """;

    public static NowPlaying? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            return new NowPlaying(
                Text(root, "title"), Text(root, "artist"), Text(root, "album"),
                Number(root, "position"), Number(root, "duration"),
                root.TryGetProperty("playing", out var playing) && playing.ValueKind == JsonValueKind.True);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static double? Number(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            && value.GetDouble() is var number && double.IsFinite(number) && number >= 0 ? number : null;
}

internal static partial class Lrc
{
    [GeneratedRegex(@"\[(\d{1,3}):(\d{1,2}(?:[.:]\d{1,3})?)\]")]
    private static partial Regex TimeTag();

    [GeneratedRegex(@"^\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.IgnoreCase)]
    private static partial Regex OffsetTag();

    /// <summary>Synced lyrics win over plain lyrics. Null when there is nothing to show.</summary>
    public static LyricsResult? Parse(string? synced, string? plain, bool instrumental)
    {
        if (instrumental) return new LyricsResult(Array.Empty<LyricLine>(), false, true);
        var timed = ParseSynced(synced);
        if (timed.Count > 0) return new LyricsResult(timed, true, false);
        var lines = (plain ?? "").Replace("\r", "").Split('\n')
            .Select(line => line.Trim())
            .ToList();
        // Keep single blank lines between verses, but not at the start or end.
        while (lines.Count > 0 && lines[0].Length == 0) lines.RemoveAt(0);
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        if (lines.Count == 0) return null;
        var result = new List<LyricLine>();
        foreach (var line in lines)
        {
            if (line.Length == 0 && result.Count > 0 && result[^1].Text.Length == 0) continue;
            result.Add(new LyricLine(null, line));
        }
        return new LyricsResult(result, false, false);
    }

    private static List<LyricLine> ParseSynced(string? synced)
    {
        var result = new List<LyricLine>();
        if (string.IsNullOrWhiteSpace(synced)) return result;
        var offset = TimeSpan.Zero;
        foreach (var raw in synced.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            var offsetMatch = OffsetTag().Match(line);
            if (offsetMatch.Success)
            {
                // A positive LRC offset shows the lyrics earlier.
                offset = TimeSpan.FromMilliseconds(-int.Parse(offsetMatch.Groups[1].Value, CultureInfo.InvariantCulture));
                continue;
            }

            var tags = TimeTag().Matches(line);
            if (tags.Count == 0 || tags[0].Index != 0) continue;
            var text = line[(tags[^1].Index + tags[^1].Length)..].Trim();
            foreach (Match tag in tags)
            {
                var minutes = int.Parse(tag.Groups[1].Value, CultureInfo.InvariantCulture);
                var seconds = double.Parse(tag.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture);
                var time = TimeSpan.FromSeconds(minutes * 60 + seconds) + offset;
                result.Add(new LyricLine(time < TimeSpan.Zero ? TimeSpan.Zero : time, text));
            }
        }

        result.Sort((a, b) => a.Time!.Value.CompareTo(b.Time!.Value));
        // A song that ends with empty timed lines has nothing to show there.
        while (result.Count > 0 && result[^1].Text.Length == 0) result.RemoveAt(result.Count - 1);
        return result.Any(line => line.Text.Length > 0) ? result : new List<LyricLine>();
    }
}

/// <summary>Finds lyrics on LRCLIB (https://lrclib.net), a free public lyrics database.</summary>
internal sealed partial class LyricsClient
{
    private const int CacheLimit = 64;
    private static readonly Uri BaseAddress = new("https://lrclib.net/");
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
    })
    {
        BaseAddress = BaseAddress,
        Timeout = TimeSpan.FromSeconds(12),
    };

    // LRCLIB asks every client to name itself. This names the app and its version only.
    internal static readonly string UserAgent =
        $"One App/{typeof(LyricsClient).Assembly.GetName().Version?.ToString(3) ?? "0"} (Windows desktop app; lyrics window)";

    private readonly Dictionary<string, LyricsLookup> cache = new();
    private readonly Queue<string> cacheOrder = new();

    [GeneratedRegex(@"\s+-\s+.*$")]
    private static partial Regex VersionSuffix();

    [GeneratedRegex(@"\s*[\(\[](?:feat\.?|ft\.?|with)\s[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex FeaturedArtists();

    /// <summary>"Song - Remastered 2011 (feat. Someone)" becomes "Song".</summary>
    internal static string CleanTitle(string title) =>
        FeaturedArtists().Replace(VersionSuffix().Replace(title.Trim(), ""), "").Trim();

    /// <summary>Spotify joins several artists with commas; LRCLIB usually lists the first one.</summary>
    internal static string PrimaryArtist(string artist) => artist.Split(',')[0].Trim();

    public async Task<LyricsLookup> FindAsync(NowPlaying song, CancellationToken cancellation)
    {
        var duration = song.Duration is > 1 and < 3600 ? (int?)Math.Round(song.Duration.Value) : null;
        var key = $"{song.TrackKey}\n{duration}";
        if (cache.TryGetValue(key, out var cached)) return cached;

        var title = song.Title.Trim();
        var artist = song.Artist.Trim();
        var cleanTitle = CleanTitle(title);
        var mainArtist = PrimaryArtist(artist);
        try
        {
            var lookup = await GetAsync(title, artist, song.Album, duration, cancellation);
            if (lookup.Status == LyricsLookupStatus.NotFound && (cleanTitle != title || mainArtist != artist) && cleanTitle.Length > 0)
                lookup = await GetAsync(cleanTitle, mainArtist, null, duration, cancellation);
            IReadOnlyList<LyricsCandidate>? candidates = null;
            if (lookup.Status == LyricsLookupStatus.NotFound && cleanTitle.Length > 0)
                (lookup, candidates) = await SearchAsync(cleanTitle, mainArtist, duration, cancellation);
            bool complete;
            (lookup, complete) = await PreferReadableAsync(lookup, candidates, title, cleanTitle, mainArtist, duration, cancellation);
            // A failed search for an Urdu copy is not remembered, so the song is looked up again next time.
            if (lookup.Status != LyricsLookupStatus.Failed && complete) Remember(key, lookup);
            return lookup;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
            && !cancellation.IsCancellationRequested)
        {
            return new LyricsLookup(LyricsLookupStatus.Failed);
        }
    }

    private static async Task<LyricsLookup> GetAsync(string title, string artist, string? album, int? duration, CancellationToken cancellation)
    {
        var query = $"api/get?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";
        if (!string.IsNullOrWhiteSpace(album)) query += $"&album_name={Uri.EscapeDataString(album)}";
        if (duration is { } seconds) query += $"&duration={seconds}";
        using var response = await SendAsync(query, cancellation);
        // LRCLIB answers a song without an artist with "bad request"; trying again cannot help.
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return new LyricsLookup(LyricsLookupStatus.NotFound);
        if (!response.IsSuccessStatusCode) return Failure(response);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
        return ToLookup(document.RootElement);
    }

    /// <summary>The best search result, and every result with lyrics within 3 seconds of the song length.</summary>
    private static async Task<(LyricsLookup Lookup, IReadOnlyList<LyricsCandidate>? Candidates)> SearchAsync(
        string title, string artist, int? duration, CancellationToken cancellation)
    {
        var query = $"api/search?track_name={Uri.EscapeDataString(title)}";
        if (artist.Length > 0) query += $"&artist_name={Uri.EscapeDataString(artist)}";
        using var response = await SendAsync(query, cancellation);
        if (!response.IsSuccessStatusCode) return (Failure(response), null);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            return (new LyricsLookup(LyricsLookupStatus.NotFound), Array.Empty<LyricsCandidate>());
        var candidates = document.RootElement.EnumerateArray()
            .Select(item => new LyricsCandidate(
                item.TryGetProperty("trackName", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() ?? "" : "",
                duration is { } d && item.TryGetProperty("duration", out var value) && value.ValueKind == JsonValueKind.Number
                    ? Math.Abs(value.GetDouble() - d) : 0d,
                ToLookup(item)))
            .Where(candidate => (duration is null || candidate.Gap <= 3) && candidate.Lookup.Status == LyricsLookupStatus.Found)
            .ToList();
        var best = candidates
            .Where(candidate => IsSameTitle(candidate.Title, title))
            .OrderByDescending(candidate => candidate.Lookup.Lyrics!.IsSynced)
            .ThenBy(candidate => candidate.Gap)
            .FirstOrDefault();
        return (best?.Lookup ?? new LyricsLookup(LyricsLookupStatus.NotFound), candidates);
    }

    // One App prefers Urdu script and Roman letters to Hindi or Gurmukhi script. LRCLIB often has the
    // same song in several scripts, and its closest match can be the Hindi one. So lyrics in Hindi or
    // Gurmukhi script, or in Roman letters that read as Hindi or Urdu, are looked for again in Urdu
    // script; Hindi or Gurmukhi script also takes Roman letters. When nothing better exists, One App
    // writes Hindi or Gurmukhi script in Roman letters itself.
    // Complete is false when the search for another script failed.
    private static async Task<(LyricsLookup Lookup, bool Complete)> PreferReadableAsync(LyricsLookup lookup,
        IReadOnlyList<LyricsCandidate>? candidates, string title, string cleanTitle, string artist, int? duration,
        CancellationToken cancellation)
    {
        if (lookup is not { Status: LyricsLookupStatus.Found, Lyrics: { IsInstrumental: false } lyrics }) return (lookup, true);
        var complete = true;
        var script = lyrics.Script;
        var wantsOther = LyricsScripts.IsIndic(script)
            || (script == LyricsScript.Latin && LyricsScripts.LooksLikeRomanHindustani(lyrics.Lines.Select(line => line.Text)));
        // Without the song length a search result could be another recording with other timing.
        if (wantsOther && duration is not null && cleanTitle.Length > 0)
        {
            try
            {
                candidates ??= (await SearchAsync(cleanTitle, artist, duration, cancellation)).Candidates;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                && !cancellation.IsCancellationRequested)
            {
                // The lyrics already found still show; another script would only be better.
            }
            complete = candidates is not null;
            if (candidates is not null && ChooseReadable(candidates, lyrics, title, cleanTitle) is { } better) lookup = better;
        }
        // Hindi or Gurmukhi lines that remain, also inside mostly English lyrics, get Roman letters.
        if (lookup.Lyrics is { } chosen && chosen.Lines.Any(line => LyricsScripts.HasIndic(line.Text)))
            lookup = lookup with { Lyrics = Romanize(chosen) };
        return (lookup, complete);
    }

    /// <summary>
    /// The same song in a preferred script: Urdu script first, then (only for Hindi or Gurmukhi
    /// script) Roman letters that read as Hindi or Urdu, then the closest length. Timed lyrics are
    /// never replaced by untimed ones. Null when no result is better. A result must have the song's title, with or
    /// without " - Remastered" and the like; "Alfaaz - Acoustic" is another recording of "Alfaaz".
    /// </summary>
    internal static LyricsLookup? ChooseReadable(IEnumerable<LyricsCandidate> candidates, LyricsResult current, string title, string cleanTitle)
    {
        var script = current.Script;
        var titles = new[] { TitleKey(FeaturedArtists().Replace(title, "")), TitleKey(cleanTitle) };
        int Rank(LyricsResult lyrics) => current.IsSynced && !lyrics.IsSynced ? -1 : lyrics.Script switch
        {
            LyricsScript.Arabic => lyrics.IsSynced ? 0 : 1,
            LyricsScript.Latin when LyricsScripts.IsIndic(script)
                && LyricsScripts.LooksLikeRomanHindustani(lyrics.Lines.Select(line => line.Text)) => lyrics.IsSynced ? 2 : 3,
            _ => -1,
        };
        return candidates
            .Where(candidate => candidate.Lookup.Lyrics is { IsInstrumental: false }
                && titles.Contains(TitleKey(FeaturedArtists().Replace(candidate.Title, ""))))
            .Select(candidate => (candidate.Lookup, candidate.Gap, Rank: Rank(candidate.Lookup.Lyrics!)))
            .Where(candidate => candidate.Rank >= 0)
            .OrderBy(candidate => candidate.Rank)
            .ThenBy(candidate => candidate.Gap)
            .Select(candidate => candidate.Lookup)
            .FirstOrDefault();
    }

    [GeneratedRegex(@"\s(?:feat\.?|ft\.?|featuring)\s.*$", RegexOptions.IgnoreCase)]
    private static partial Regex OpenFeaturedArtists();

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*[\)\]]")]
    private static partial Regex BracketText();

    /// <summary>
    /// LRCLIB finds words inside titles, so "Dil" also returns "Binte Dil". Version names, text in
    /// brackets, guest artists, accents and "&amp;" do not make another song.
    /// </summary>
    internal static bool IsSameTitle(string candidate, string title)
    {
        static string[] Keys(string value) => new[] { value, CleanTitle(value), BracketText().Replace(value, ""), BracketText().Replace(CleanTitle(value), ""),
            OpenFeaturedArtists().Replace(BracketText().Replace(value, ""), "") }
            .Select(text => TitleKey(new string(text.Replace("&", "and").Normalize(System.Text.NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray())))
            .Where(key => key.Length > 0).ToArray();
        var wanted = Keys(title);
        // A title of signs only, such as "?", has nothing to compare.
        return wanted.Length == 0 || Keys(candidate).Intersect(wanted).Any();
    }

    private static string TitleKey(string title) =>
        new(title.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    internal static LyricsResult Romanize(LyricsResult lyrics) => new(
        lyrics.Lines.Select(line => line with { Text = LyricsScripts.Romanize(line.Text) }).ToList(),
        lyrics.IsSynced, lyrics.IsInstrumental, IsRomanized: true);

    private static Task<HttpResponseMessage> SendAsync(string query, CancellationToken cancellation)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, query);
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        return Http.SendAsync(request, cancellation);
    }

    private static LyricsLookup Failure(HttpResponseMessage response) =>
        new(LyricsLookupStatus.Failed, RetryAfter: response.Headers.RetryAfter?.Delta);

    internal static LyricsLookup ToLookup(JsonElement item)
    {
        string? Text(string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        var instrumental = item.TryGetProperty("instrumental", out var flag) && flag.ValueKind == JsonValueKind.True;
        var lyrics = Lrc.Parse(Text("syncedLyrics"), Text("plainLyrics"), instrumental);
        return lyrics is null ? new LyricsLookup(LyricsLookupStatus.NotFound) : new LyricsLookup(LyricsLookupStatus.Found, lyrics);
    }

    private void Remember(string key, LyricsLookup lookup)
    {
        if (cache.TryAdd(key, lookup)) cacheOrder.Enqueue(key);
        while (cacheOrder.Count > CacheLimit) cache.Remove(cacheOrder.Dequeue());
    }
}
