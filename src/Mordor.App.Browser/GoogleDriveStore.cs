using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Mordor.Core;

namespace Mordor.App;

/// <summary>
/// The hidden app folder of the player's own Google Drive (Drive API v3, <c>spaces=appDataFolder</c>) as
/// CloudSaves' store. Only this app can see the folder, and this app can see nothing else in the
/// Drive (the <c>drive.appdata</c> permission). The labels are Drive's appProperties. Called with the
/// token DriveSync holds; a refused token is a <see cref="CloudSignInException"/>.
/// </summary>
internal sealed class GoogleDriveStore : ICloudStore
{
    private const string Api = "https://www.googleapis.com/drive/v3/files";
    private const string Upload = "https://www.googleapis.com/upload/drive/v3/files";
    private const string Fields = "id,name,modifiedTime,size,appProperties";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private readonly Func<string?> _token;

    public GoogleDriveStore(Func<string?> token) => _token = token;

    public async Task<List<CloudFile>> List()
    {
        var found = new List<CloudFile>();
        string? page = null;
        do
        {
            string url = $"{Api}?spaces=appDataFolder&pageSize=1000&fields=nextPageToken,files({Fields})"
                         + (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : "");
            using var doc = JsonDocument.Parse(await Send(HttpMethod.Get, url, null));
            foreach (var f in doc.RootElement.GetProperty("files").EnumerateArray()) found.Add(Read(f));
            page = doc.RootElement.TryGetProperty("nextPageToken", out var p) ? p.GetString() : null;
        } while (page != null);
        return found;
    }

    public async Task<byte[]> Read(CloudFile file) => await Send(HttpMethod.Get, $"{Api}/{Uri.EscapeDataString(file.Id)}?alt=media", null);

    public async Task<CloudFile> Write(string name, byte[] data, IReadOnlyDictionary<string, string> props, CloudFile? replacing)
    {
        var meta = new MemoryStream();
        using (var w = new Utf8JsonWriter(meta))
        {
            w.WriteStartObject();
            w.WriteString("name", name);
            if (replacing == null)
            {
                w.WriteStartArray("parents");
                w.WriteStringValue("appDataFolder");
                w.WriteEndArray();
            }
            w.WriteStartObject("appProperties");
            foreach (var (k, v) in props) w.WriteString(k, v);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        var body = new MultipartContent("related");
        var json = new ByteArrayContent(meta.ToArray());
        json.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "UTF-8" };
        var bytes = new ByteArrayContent(data);
        bytes.Headers.ContentType = new MediaTypeHeaderValue(name.EndsWith(".zip", StringComparison.Ordinal) ? "application/zip" : "text/plain");
        body.Add(json);
        body.Add(bytes);
        string url = replacing == null
            ? $"{Upload}?uploadType=multipart&fields={Fields}"
            : $"{Upload}/{Uri.EscapeDataString(replacing.Id)}?uploadType=multipart&fields={Fields}";
        using var doc = JsonDocument.Parse(await Send(replacing == null ? HttpMethod.Post : HttpMethod.Patch, url, body));
        return Read(doc.RootElement);
    }

    public async Task Delete(CloudFile file) => await Send(HttpMethod.Delete, $"{Api}/{Uri.EscapeDataString(file.Id)}", null);

    private async Task<byte[]> Send(HttpMethod method, string url, HttpContent? content)
    {
        string token = _token() ?? throw new CloudSignInException("Sign in to Google Drive again to keep your saves there.");
        using var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Http.SendAsync(request);
        byte[] answer = await response.Content.ReadAsByteArrayAsync();
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new CloudSignInException("Google Drive asked to sign in again.");
        if (!response.IsSuccessStatusCode)
            throw new Exception($"Google Drive answered {(int)response.StatusCode}: {Reason(answer)}");
        return answer;
    }

    private static string Reason(byte[] answer)
    {
        try
        {
            using var doc = JsonDocument.Parse(answer);
            if (doc.RootElement.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m)) return m.GetString() ?? "";
        }
        catch { }
        string text = Encoding.UTF8.GetString(answer);
        return text.Length > 200 ? text[..200] : text;
    }

    private static CloudFile Read(JsonElement f)
    {
        var props = new Dictionary<string, string>(StringComparer.Ordinal);
        if (f.TryGetProperty("appProperties", out var ap))
            foreach (var p in ap.EnumerateObject()) props[p.Name] = p.Value.GetString() ?? "";
        DateTime modified = f.TryGetProperty("modifiedTime", out var t)
                            && DateTime.TryParse(t.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var m)
            ? m : DateTime.MinValue;
        long size = f.TryGetProperty("size", out var s) && long.TryParse(s.GetString(), out long n) ? n : 0;
        return new CloudFile(f.GetProperty("id").GetString() ?? "", f.GetProperty("name").GetString() ?? "", modified, size, props);
    }
}
