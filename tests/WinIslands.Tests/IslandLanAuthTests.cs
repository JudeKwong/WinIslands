using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WinIslands.Services;

namespace WinIslands.Tests;

/// <summary>局域网配对 / 令牌授权（#29 手机集成）。</summary>
public class IslandLanAuthTests : IDisposable
{
    private readonly string _origAppData;

    public IslandLanAuthTests()
    {
        _origAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(Path.GetTempPath(), "WinIslandsLanTests-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("WINISLANDS_APPDATA", dir);
        Directory.CreateDirectory(dir);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("WINISLANDS_APPDATA", null);
        Environment.SetEnvironmentVariable("APPDATA", _origAppData);
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static string Sha256Hex(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    [Fact]
    public void Lan_Request_Without_Credentials_Is_Rejected()
    {
        var s = new AppSettings();
        Assert.False(IslandApiServer.AuthorizeRequest(isLocalRequest: false, s, presentedToken: null));
    }

    [Fact]
    public void Local_Request_Without_Credentials_Keeps_Legacy_Behaviour()
    {
        var s = new AppSettings();
        Assert.True(IslandApiServer.AuthorizeRequest(isLocalRequest: true, s, presentedToken: null));
    }

    [Fact]
    public void Paired_Device_Does_Not_Break_Native_Loopback_Clients()
    {
        var s = new AppSettings();
        s.IslandApiPairedDevices.Add(new IslandPairedDevice
        {
            Id = "d1", Name = "iPhone", TokenHash = IslandApiServer.HashToken(IslandApiServer.GenerateToken()),
            CreatedAt = DateTime.Now, LastSeenAt = DateTime.Now,
        });

        // PowerShell / curl / Stream Deck on this machine keep working after pairing...
        Assert.True(IslandApiServer.AuthorizeRequest(true, s, null));
        // ...but a browser page on loopback (which sends Origin) needs the token.
        Assert.False(IslandApiServer.AuthorizeRequest(true, s, null, isBrowserRequest: true));
        Assert.False(IslandApiServer.AuthorizeRequest(false, s, null));
    }

    [Fact]
    public void Explicit_Local_Token_Still_Forces_Loopback_Auth()
    {
        var s = new AppSettings { IslandApiToken = IslandApiServer.GenerateToken() };
        Assert.False(IslandApiServer.AuthorizeRequest(true, s, null));
        Assert.True(IslandApiServer.AuthorizeRequest(true, s, s.IslandApiToken));
    }
    [Fact]
    public void Master_Token_Works_From_Lan()
    {
        var s = new AppSettings { IslandApiLanToken = IslandApiServer.GenerateToken() };
        Assert.True(IslandApiServer.AuthorizeRequest(false, s, s.IslandApiLanToken));
        Assert.False(IslandApiServer.AuthorizeRequest(false, s, "wrong-token"));
    }

    [Fact]
    public void Paired_Device_Token_Works_And_Is_Stored_Hashed()
    {
        var token = IslandApiServer.GenerateToken();
        var s = new AppSettings();
        s.IslandApiPairedDevices.Add(new IslandPairedDevice
        {
            Id = "d1", Name = "iPhone", TokenHash = IslandApiServer.HashToken(token),
            CreatedAt = DateTime.Now, LastSeenAt = DateTime.Now,
        });

        Assert.True(IslandApiServer.AuthorizeRequest(false, s, token));
        Assert.False(IslandApiServer.AuthorizeRequest(false, s, token + "x"));
        Assert.NotEqual(token, s.IslandApiPairedDevices[0].TokenHash);
        Assert.Equal(Sha256Hex(token), s.IslandApiPairedDevices[0].TokenHash);
    }

    [Fact]
    public async Task Pairing_Code_Issues_Token_And_Invalid_Code_Is_Rejected()
    {
        var service = new SettingsService();
        var port = FreePort();
        service.Current.IslandApiPort = port;
        service.Current.IslandApiEnabled = true;
        service.Current.IslandApiPairingCode = "424242";
        service.Current.IslandApiPairingExpiresAt = DateTime.Now.AddMinutes(5);

        using var server = new IslandApiServer(service);
        server.Start();
        Assert.True(server.IsRunning);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        var bad = await http.PostAsJsonAsync("v1/pair", new { code = "000000", device_name = "test" });
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);

        var ok = await http.PostAsJsonAsync("v1/pair", new { code = "424242", device_name = "Pixel" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var json = await ok.Content.ReadFromJsonAsync<JsonElement>();
        var token = json.GetProperty("token").GetString();
        Assert.False(string.IsNullOrWhiteSpace(token));

        Assert.Single(service.Current.IslandApiPairedDevices);
        Assert.Equal(IslandApiServer.HashToken(token!), service.Current.IslandApiPairedDevices[0].TokenHash);
        Assert.True(string.IsNullOrEmpty(service.Current.IslandApiPairingCode)); // one-time code

        using var authed = new HttpRequestMessage(HttpMethod.Get, "v1/status");
        authed.Headers.Add("X-WinIslands-Token", token);
        var status = await http.SendAsync(authed);
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        var body = await status.Content.ReadAsStringAsync();
        Assert.Contains("\"app\"", body);
    }

    [Fact]
    public async Task Pairing_Locks_Code_After_Five_Failures()
    {
        var service = new SettingsService();
        var port = FreePort();
        service.Current.IslandApiPort = port;
        service.Current.IslandApiPairingCode = "111111";
        service.Current.IslandApiPairingExpiresAt = DateTime.Now.AddMinutes(5);

        using var server = new IslandApiServer(service);
        server.Start();
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        for (var i = 0; i < 4; i++)
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await http.PostAsJsonAsync("v1/pair", new { code = "222222" })).StatusCode);

        // The fifth wrong attempt burns the code immediately and reports 429.
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await http.PostAsJsonAsync("v1/pair", new { code = "222222" })).StatusCode);
        Assert.True(string.IsNullOrEmpty(service.Current.IslandApiPairingCode));

        // A newly generated code starts a fresh five-attempt budget.
        service.Current.IslandApiPairingCode = "333333";
        service.Current.IslandApiPairingExpiresAt = DateTime.Now.AddMinutes(5);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await http.PostAsJsonAsync("v1/pair", new { code = "999999" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await http.PostAsJsonAsync("v1/pair", new { code = "333333" })).StatusCode);
    }

    [Fact]
    public async Task Mobile_App_Is_Served_And_Devices_Require_Master_Access()
    {
        var service = new SettingsService();
        var port = FreePort();
        service.Current.IslandApiPort = port;
        using var server = new IslandApiServer(service);
        server.Start();
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        var page = await http.GetAsync("");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("WinIslands", html);
        Assert.Contains("/v1/pair", html);

        var manifest = await http.GetAsync("manifest.webmanifest");
        Assert.Equal(HttpStatusCode.OK, manifest.StatusCode);
        Assert.Contains("WinIslands Remote", await manifest.Content.ReadAsStringAsync());

        var devices = await http.GetAsync("v1/devices");
        Assert.Equal(HttpStatusCode.OK, devices.StatusCode); // loopback = master access
    }
}
