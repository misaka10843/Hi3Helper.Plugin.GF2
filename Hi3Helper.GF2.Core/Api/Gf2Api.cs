using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hi3Helper.GF2.Core.Api;

public sealed record LauncherConfig
{
    [JsonPropertyName("game_client_version")] public required string ClientVersion { get; init; }
    [JsonPropertyName("ab_resource_version")] public required string ResourceVersion { get; init; }
    [JsonPropertyName("game_download_addr")] public required string ClientBase { get; init; }
    [JsonPropertyName("ab_resource_addr")] public required string ResourceBase { get; init; }
    [JsonPropertyName("nexon_plug_version")] public string? LauncherVersion { get; init; }
    [JsonPropertyName("nexon_plug_addr")] public string? LauncherBase { get; init; }
    [JsonPropertyName("compatible_version")] public string? CompatibleVersion { get; init; }
    [JsonPropertyName("resource_update_switch")] public bool ResourceUpdateSwitch { get; init; }
    [JsonPropertyName("head_pic")] public LauncherPicture? HeadPicture { get; init; }
    public string ResourceId => Gf2Version.Parse(ResourceVersion).Resource.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public Uri ManifestUri => Gf2Api.Https(ResourceBase.TrimEnd('/') + "/AssetBundles_Windows/" + ResourceId + "/Version.txt");
    public Uri ClientUri => Gf2Api.Https(ClientBase.TrimEnd('/') + "/" + ClientVersion + "/GF2_Exilium_Origin.zip");
    public string CacheVersion => ClientVersion + ".999999." + ResourceId;
}

public sealed record LauncherPicture
{
    [JsonPropertyName("pic_url")] public string? ImageUrl { get; init; }
    [JsonPropertyName("jump_url")] public string? ClickUrl { get; init; }
}

public sealed record Gf2News(int Id, int Type, string Title, string Date, string Url);

public readonly record struct Gf2Version(int Major, int Minor, int Client, int Code, int Resource)
{
    public static Gf2Version Parse(string input)
    {
        string[] p = input.Split('.');
        if (p.Length != 5 || p.Any(x => !int.TryParse(x, out int n) || n < 0))
            throw new InvalidDataException("Expected a five-part GF2 resource version.");
        return new(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]), int.Parse(p[4]));
    }
}

[JsonSerializable(typeof(LauncherConfig))]
[JsonSerializable(typeof(Dictionary<string, string>))]
public partial class Gf2JsonContext : JsonSerializerContext;

public sealed class Gf2Api(HttpClient http)
{
    public const string ConfigEndpoint = "https://gf2-zoneinfo.sunborngame.com/flexible_config";
    public const string UpdateEndpoint = "https://gf2-zoneinfo.sunborngame.com/check_update";

    public async Task<LauncherConfig> GetConfigAsync(CancellationToken token = default)
    {
        string text = await http.GetStringAsync(ConfigEndpoint + "?version=1.0.8", token);
        return ParseConfig(text);
    }

    public static LauncherConfig ParseConfig(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        JsonElement root = document.RootElement;
        if (root.GetProperty("code").GetInt32() != 0) throw new InvalidDataException("GF2 configuration API failed.");
        JsonElement data = root.GetProperty("data").GetProperty("flexible_config").GetProperty("nexon_plug");
        string nested = data.ValueKind == JsonValueKind.String ? data.GetString()! : data.GetRawText();
        LauncherConfig result;
        try { result = JsonSerializer.Deserialize(nested, Gf2JsonContext.Default.LauncherConfig)!; }
        catch (JsonException) { result = JsonSerializer.Deserialize(nested.Replace("\\\"", "\""), Gf2JsonContext.Default.LauncherConfig)!; }
        _ = result.ManifestUri;
        _ = result.ClientUri;
        if (result.ClientVersion.Split('.').Length != 3 || result.ClientVersion.Split('.').Any(x => !int.TryParse(x, out int n) || n < 0))
            throw new InvalidDataException("Invalid client version.");
        Gf2Version v = Gf2Version.Parse(result.ResourceVersion);
        if ($"{v.Major}.{v.Minor}.{v.Client}" != result.ClientVersion) throw new InvalidDataException("Inconsistent client/resource versions.");
        return result;
    }

    public async Task<string> CheckUpdateAsync(string client, string resource, CancellationToken token = default)
        => await http.GetStringAsync(UpdateEndpoint + "?version=1.0.8&game_client_version=" + Uri.EscapeDataString(client)
            + "&ab_resource_version=" + Uri.EscapeDataString(resource), token);

    public async Task<IReadOnlyList<ResourceFile>> GetManifestAsync(LauncherConfig config, CancellationToken token = default)
        => ResourceManifest.Parse(await http.GetStringAsync(config.ManifestUri, token), config);

    public async Task<IReadOnlyList<Gf2News>> GetNewsAsync(CancellationToken token = default)
    {
        Task<string>[] requests = Enumerable.Range(1, 3).Select(type => http.GetStringAsync(
            "https://gf2-web-preregister-api.sunborngame.com/website/news_list/" + type, token)).ToArray();
        string[] responses = await Task.WhenAll(requests);
        return responses.SelectMany(ParseNews).ToArray();
    }

    public static IReadOnlyList<Gf2News> ParseNews(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        JsonElement root = document.RootElement;
        if (root.GetProperty("code").GetInt32() != 0) throw new InvalidDataException("GF2 news API failed.");
        List<Gf2News> result = [];
        foreach (JsonElement entry in root.GetProperty("data").GetProperty("list").EnumerateArray())
        {
            int id = entry.GetProperty("Id").GetInt32();
            int type = entry.GetProperty("Type").GetInt32();
            if (id <= 0 || type is < 1 or > 3) throw new InvalidDataException("Invalid news identifier.");
            result.Add(new(id, type, entry.GetProperty("Title").GetString() ?? string.Empty,
                entry.GetProperty("Date").GetString() ?? string.Empty,
                $"https://gf2.sunborngame.com/NewsInfo?typeId={type}&id={id}"));
        }
        return result;
    }

    public async Task<IReadOnlyList<Gf2Carousel>> GetCarouselAsync(CancellationToken token = default)
        => ParseCarousel(await http.GetStringAsync("https://gf2-web-preregister-api.sunborngame.com/website/rotation", token));

    public static IReadOnlyList<Gf2Carousel> ParseCarousel(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        JsonElement root = document.RootElement;
        if (root.GetProperty("code").GetInt32() != 0) throw new InvalidDataException("GF2 carousel API failed.");
        List<Gf2Carousel> result = [];
        foreach (JsonElement entry in root.GetProperty("data").GetProperty("list").EnumerateArray())
        {
            string? image = entry.TryGetProperty("LauncherUrl", out JsonElement launcher) ? launcher.GetString() : null;
            if (string.IsNullOrWhiteSpace(image)) image = entry.GetProperty("PicUrl").GetString();
            string? link = entry.TryGetProperty("JumpUrl", out JsonElement jump) ? jump.GetString() : null;
            link = string.IsNullOrWhiteSpace(link) ? "https://gf2.sunborngame.com/" : link.Replace("\\u0026", "&", StringComparison.OrdinalIgnoreCase);
            result.Add(new(Https(image!).AbsoluteUri, Https(link).AbsoluteUri));
        }
        return result;
    }

    public static Uri Https(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) || uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidDataException("Expected an HTTPS resource URL.");
        return uri;
    }
}
