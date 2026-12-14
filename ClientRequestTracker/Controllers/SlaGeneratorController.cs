using System.Text.Json;
using ClientRequestTracker.Models;
using ClientRequestTracker.Repositories;
using ClientRequestTracker.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClientRequestTracker.Controllers
{
    /// <summary>
    /// Software Support SLA Generator. The form and .docx filling run in the browser.
    /// The server serves the page and the Word template, and stores FMS Tech people, the shared
    /// team details and saved clients, all behind the same policy.
    /// </summary>
    [Authorize(Policy = Policies.SlaGenerator)]
    public class SlaGeneratorController : Controller
    {
        private const string TemplateResource = "ClientRequestTracker.Resources.SlaGenerator.SlaTemplate.docx";
        private const string DocxMime = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

        // Size caps for stored form answers. Wording edits make a client larger than the team details.
        private const int MaxClientJsonChars = 1_000_000;
        private const int MaxTeamJsonChars = 20_000;
        private const int MaxMembersPerSave = 20;

        private readonly ISlaRepository _sla;
        private readonly ICurrentUser _me;

        public SlaGeneratorController(ISlaRepository sla, ICurrentUser me)
        {
            _sla = sla;
            _me = me;
        }

        // Short hash of the embedded template. The page adds it to the template URL, so a browser that
        // cached an older template under a different URL can never reuse it after the template changes.
        internal static readonly Lazy<string> TemplateVersion = new(() =>
        {
            using var s = typeof(SlaGeneratorController).Assembly.GetManifestResourceStream(TemplateResource);
            return s == null ? "0" : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s))[..12];
        });

        public IActionResult Index()
        {
            ViewData["TemplateVersion"] = TemplateVersion.Value;
            return View();
        }

        [HttpGet]
        public IActionResult Template()
        {
            var stream = typeof(SlaGeneratorController).Assembly.GetManifestResourceStream(TemplateResource);
            if (stream == null) return NotFound();

            // Private: the template must not sit in a shared cache where unauthorized users could get it.
            // no-cache: a browser must not keep an old template after an update, because the form and template change together.
            Response.Headers.CacheControl = "private, no-cache";
            return File(stream, DocxMime);
        }

        // ---- stored data (JSON endpoints used by sla-generator.js) ----------------------------

        /// <summary>Everything the page needs on open: FMS Tech people, team details, saved client list.</summary>
        [HttpGet]
        public async Task<IActionResult> Data()
        {
            NoStore();
            var team = await _sla.GetSettingAsync(SlaRepository.TeamDetailsKey);
            return Json(new
            {
                members = await _sla.GetMembersAsync(),
                team = team == null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(team),
                clients = await _sla.GetClientsAsync(),
            });
        }

        public sealed class SaveTeamRequest
        {
            public JsonElement Team { get; set; }
            public List<SlaTeamMember>? Members { get; set; }
        }

        /// <summary>Saves the shared team details and adds or updates the people named in them.</summary>
        [HttpPost]
        public async Task<IActionResult> SaveTeam([FromBody] SaveTeamRequest? req)
        {
            if (req == null || !IsFlatObject(req.Team)) return BadRequest(new { error = "Team details must be a JSON object." });
            var teamJson = req.Team.GetRawText();
            if (teamJson.Length > MaxTeamJsonChars) return BadRequest(new { error = "Team details are too large." });

            var members = (req.Members ?? new())
                .Select(m => new SlaTeamMember
                {
                    Name = Clip(m?.Name, 200),
                    JobTitle = Clip(m?.JobTitle, 200),
                    Email = Clip(m?.Email, 256),
                    Phone = Clip(m?.Phone, 100),
                })
                .Where(m => m.Name.Length > 0)
                .GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.Last())
                .ToList();
            if (members.Count > MaxMembersPerSave) return BadRequest(new { error = "Too many people in one save." });

            await _sla.SetSettingAsync(SlaRepository.TeamDetailsKey, teamJson, _me.Id);
            if (members.Count > 0) await _sla.UpsertMembersAsync(members, _me.Id);
            return Json(new { members = await _sla.GetMembersAsync() });
        }

        [HttpPost]
        public async Task<IActionResult> DeleteMember(int id)
        {
            await _sla.DeleteMemberAsync(id);
            return Json(new { members = await _sla.GetMembersAsync() });
        }

        /// <summary>Returns one saved client's form answers, exactly as saved.</summary>
        [HttpGet]
        public async Task<IActionResult> Client(int id)
        {
            NoStore();
            var json = await _sla.GetClientDataAsync(id);
            return json == null ? NotFound() : Content(json, "application/json");
        }

        /// <summary>Saves the form answers under the client's legal name. Same name = same client, updated in place.</summary>
        [HttpPost]
        public async Task<IActionResult> SaveClient([FromBody] JsonElement data)
        {
            if (!IsFlatObject(data, allowObjects: true)) return BadRequest(new { error = "Client data must be a JSON object." });
            var json = data.GetRawText();
            if (json.Length > MaxClientJsonChars) return BadRequest(new { error = "This client is too large to save." });

            var name = data.TryGetProperty("client_name", out var n) && n.ValueKind == JsonValueKind.String ? Clip(n.GetString(), 300) : "";
            if (name.Length == 0) return BadRequest(new { error = "Enter the client legal name before saving." });
            var shortName = data.TryGetProperty("client_short", out var s) && s.ValueKind == JsonValueKind.String ? Clip(s.GetString(), 200) : "";

            var id = await _sla.SaveClientAsync(name, shortName, json, _me.Id);
            return Json(new { id, clients = await _sla.GetClientsAsync() });
        }

        [HttpPost]
        public async Task<IActionResult> DeleteClient(int id)
        {
            await _sla.DeleteClientAsync(id);
            return Json(new { clients = await _sla.GetClientsAsync() });
        }

        private void NoStore() => Response.Headers.CacheControl = "private, no-store";

        private static string Clip(string? s, int max)
        {
            s = (s ?? "").Trim();
            return s.Length > max ? s[..max] : s;
        }

        // Form answers are a flat object of strings, numbers and booleans. A client also carries
        // "wording", an object of paragraph edits, so objects are allowed one level down there.
        private static bool IsFlatObject(JsonElement e, bool allowObjects = false)
        {
            if (e.ValueKind != JsonValueKind.Object) return false;
            foreach (var p in e.EnumerateObject())
            {
                switch (p.Value.ValueKind)
                {
                    case JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null:
                        break;
                    case JsonValueKind.Object when allowObjects:
                        break;
                    default:
                        return false;
                }
            }
            return true;
        }
    }
}
