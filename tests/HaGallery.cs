using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Isola.App;
using Isola.Services;

namespace Isola.Tests;

/// <summary>
/// Every kind of entity in a Home Assistant states dump (GET /api/states, saved to a file) drawn on the island's Home
/// tab, eight to a picture, to look over how each kind shows. The dump stays wherever it's kept: nothing of it is
/// written here, and the pictures go to the folder given.
/// </summary>
static class HaGallery
{
    /// <summary>The kinds the settings let you put on the island.</summary>
    internal static readonly string[] Kinds = { "light", "switch", "climate", "fan", "scene", "script", "automation", "button", "input_button", "input_boolean",
        "media_player", "cover", "lock", "humidifier", "select", "input_select", "number", "input_number", "sensor", "binary_sensor", "vacuum" };

    public static void Run(string statesFile, string outDir, string only = null)
    {
        Directory.CreateDirectory(outDir);
        var states = JsonNode.Parse(File.ReadAllText(statesFile))!.AsArray();
        var fake = new FakeHa();
        foreach (var s in states) fake.States[(string)s!["entity_id"]!] = s.ToJsonString();
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            foreach (var kind in Kinds.Where(k => only == null || k == only))
            {
                var ids = states.Select(s => (string)s!["entity_id"]!).Where(id => id.StartsWith(kind + ".")).ToList();
                for (int page = 0; page * 8 < ids.Count; page++)
                {
                    Ui.Reset();
                    var clock = new FakeClock(); Ui.Clock = clock;
                    var cfg = new Config { HelloOnLaunch = false, HaBaseUrl = $"http://127.0.0.1:{port}", HaToken = "t", HaEntities = ids.Skip(page * 8).Take(8).ToList() };
                    var isl = new Island.Island(cfg, new FakeHost(), clock) { Svc = new Hub() };
                    isl.Start(); clock.Advance(1.0, isl);
                    var ha = new HomeAssistant(clock, fake) { BaseUrl = () => cfg.HaBaseUrl, Token = () => "t", Wanted = () => cfg.HaEntities };
                    isl.Svc.Ha = ha;
                    ha.RefreshAsync().Wait(); Ui.Drain();
                    isl.Expand(isl.P.Dashboard.TabIndex("home"));
                    using var off = new Scenarios.Offscreen(1000, 520);
                    for (int f = 0; f < 90; f++) { clock.Advance(1 / 60.0, isl); off.Draw(c => isl.Render(c)); }
                    off.SavePng(Path.Combine(outDir, $"{kind}-{page + 1}.png"));
                    Console.WriteLine($"{kind}-{page + 1}: {string.Join(", ", cfg.HaEntities.Select(id => $"{id.Split('.')[0]}={ha.Entities.GetValueOrDefault(id)?.State}"))}");
                }
            }
        }
        finally { listener.Stop(); }
    }
}
