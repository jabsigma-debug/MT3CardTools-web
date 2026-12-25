#nullable enable
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using MT3CardTools.Properties;
using MT3CardTools.Src.CardTools;
using MT3CardTools.Src.CardTools.Data;
using MT3CardTools.Src.CardTools.Objects;
using MT3CardTools.Src.GameTools;
using MT3CardTools.Src.Helpers;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{
  o.MultipartBodyLengthLimit = 300_000_000;
});

var app = builder.Build();
var cfg = Settings.Default;
var js = new JsonSerializerOptions { IncludeFields = true };

app.Use(async (c, next) =>
{
  try { await next(); }
  catch (Exception e) { c.Response.StatusCode = 400; await c.Response.WriteAsync(e.Message); }
});
app.UseDefaultFiles();
app.UseStaticFiles();

void NeedKeys()
{
  if (string.IsNullOrWhiteSpace(cfg.Data1Key) ||
      string.IsNullOrWhiteSpace(cfg.Data2KeyTable) ||
      string.IsNullOrWhiteSpace(cfg.MacKeyTable))
    throw new Exception("Encryption keys are incomplete! Please set up keys in the Keys & Settings tab first.");
}

ICard Make(Card.EVersion v) => v.ToString()[..4] switch
{
  "v337" => new Card_v337(),
  "v363" => new Card_v363(),
  "v386" => new Card_v386(),
  _ => throw new Exception("Editor does not support version " + v)
};

object Part(ICard c, int n) => c.GetType().GetProperty("Data_" + n)!.GetValue(c)!;

IResult View(Card card, ICard o, bool mac, bool sum, uint? cardGenCount = null) => Results.Json(new
{
  version = card.Version.ToString(),
  mac,
  sum,
  raw = card.RawData == null ? null : Convert.ToBase64String(card.RawData),
  data1 = JsonSerializer.SerializeToNode(Part(o, 1), Part(o, 1).GetType(), js),
  data2 = JsonSerializer.SerializeToNode(Part(o, 2), Part(o, 2).GetType(), js),
  cardGenCount = cardGenCount ?? cfg.CardGenCount
});

Card Open(string raw)
{
  NeedKeys();
  var bytes = Convert.FromBase64String(raw);
  if (bytes.Length < 207) throw new Exception("Card file is too small (minimum 207 bytes).");
  var c = new Card(bytes);
  c.Read();
  return c;
}

string NormalizeName(string? name) => (name ?? "").MakeGameFriendly().ToFullWidth();

app.MapGet("/api/versions", () =>
  Enum.GetNames<Card.EVersion>()
      .Where(n => !n.StartsWith("v307") && !n.StartsWith("v322"))
      .OrderBy(n => n));

app.MapGet("/api/tables", (string version) =>
{
  var v = Enum.Parse<Card.EVersion>(version);
  var s = version[..4];
  var r = new Dictionary<string, Dictionary<int, string>>();
  var all = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
  foreach (var t in typeof(Card).Assembly.GetTypes().Where(t => t.Namespace?.EndsWith(".Data") == true && (t.Name.EndsWith(s) || t.Name == "Courses")))
    foreach (var f in t.GetFields(all).Where(f => f.Name.EndsWith("Table")))
    {
      var key = f.Name[..^5];
      if (f.GetValue(null) is string[] a)
        r[key] = a.Select((x, i) => (x, i)).ToDictionary(p => p.i, p => p.x);
      else if (f.GetValue(null) is ComboBoxItem[] c)
        r[key] = c.DistinctBy(x => x.Id).ToDictionary(x => x.Id, x => x.Text);
    }
  var titles = typeof(Card).Assembly.GetTypes().First(t => t.Name == "Titles_" + s).GetMethod("GetTitleList")!;
  r["Title"] = ((string[])titles.Invoke(null, new object[] { v })!).Select((x, i) => (x, i)).ToDictionary(p => p.i, p => p.x);
  return r;
});

app.MapPost("/api/normalize-name", (NameReq r) => Results.Json(new { name = NormalizeName(r.name) }));

app.MapPost("/api/load", (Req r) =>
{
  var c = Open(r.raw!);
  var o = Make(c.Version);
  o.Load(c.Data1, c.Data2);
  return View(c, o, c.HasCorrectMac, c.HasCorrectSum);
});

app.MapPost("/api/new", (GenReq r) =>
{
  NeedKeys();
  var v = Enum.Parse<Card.EVersion>(r.version!);
  var o = Make(v);
  var card = new Card(v);

  uint id1 = r.id1 ?? cfg.CardGenMachineSerial;
  uint id2 = r.id2 ?? (cfg.CardGenCount + 1);
  string name = NormalizeName(r.name);
  byte car = r.car ?? 0;
  bool idDevel = r.idDevel ?? true;
  bool isSpecial = r.isPresentOrSpecial ?? false;
  bool verUp = r.verUp ?? false;

  if (o is Card_v337 a)
  {
    a.Data_1.Id1 = id1;
    a.Data_1.Id2 = id2;
    a.Data_1.Name = name;
    a.Data_1.Hp600IdDevel = idDevel;
    a.Data_2.Car = car;
    a.Data_2.Overhaul = (byte)(isSpecial ? 61 : 60);
  }
  else if (o is Card_v363 b)
  {
    if (string.IsNullOrEmpty(cfg.PadKeyTable))
      throw new Exception("Pad Key Table is required to generate v363 cards.");
    b.Data_1.Id1 = verUp ? 999999u : id1;
    b.Data_1.Id2 = verUp ? 999999u : id2;
    b.Data_1.Name = verUp ? "３ＤＸ" : name;
    b.Data_1.RenewalIdDevel = verUp ? false : idDevel;
    b.Data_2.Car = car;
    b.Data_2.Overhaul = (byte)(verUp ? 62 : (isSpecial ? 61 : 60));
    if (verUp) b.Data_2.OdoCount = 2;
  }
  else if (o is Card_v386 d)
  {
    if (string.IsNullOrEmpty(cfg.PadKeyTable))
      throw new Exception("Pad Key Table is required to generate v386 cards.");
    d.Data_1.Id1 = id1;
    d.Data_1.Id2 = id2;
    d.Data_1.Name = name;
    d.Data_1.RenewalIdDevel = idDevel;
    d.Data_2.Car = car;
    d.Data_2.Overhaul = (byte)(isSpecial ? 61 : 60);
  }

  o.GeneratePad(card);
  card.SetObject(o);
  card.Write();

  if (r.incrementCount != false)
  {
    cfg.CardGenCount += 1;
    cfg.Save();
  }

  return View(card, o, true, true, cfg.CardGenCount);
});

app.MapPost("/api/save", (Req r) =>
{
  NeedKeys();
  var version = Enum.Parse<Card.EVersion>(r.version!);
  Card card;
  if (string.IsNullOrEmpty(r.raw))
  {
    card = new Card(version);
  }
  else
  {
    card = Open(r.raw);
    if (Make(card.Version).GetType() != Make(version).GetType())
      throw new Exception("Version swap is only supported within the same game series (region swap).");
    card.Version = version;
  }

  var o = Make(version);
  foreach (var (n, node) in new[] { (1, r.data1!), (2, r.data2!) })
  {
    var p = o.GetType().GetProperty("Data_" + n)!;
    p.SetValue(o, node.Deserialize(p.PropertyType, js));
  }

  if (o is Card_v337 a) a.Data_1.Name = NormalizeName(a.Data_1.Name);
  else if (o is Card_v363 b) b.Data_1.Name = NormalizeName(b.Data_1.Name);
  else if (o is Card_v386 d) d.Data_1.Name = NormalizeName(d.Data_1.Name);

  if (string.IsNullOrEmpty(r.raw))
  {
    if (o is not Card_v337 && string.IsNullOrEmpty(cfg.PadKeyTable))
      throw new Exception("Pad Key Table is required for v363/v386 cards.");
    o.GeneratePad(card);
  }

  card.SetObject(o);
  card.Write();
  return Results.Json(new
  {
    raw = Convert.ToBase64String(card.RawData),
    version = card.Version.ToString(),
    mac = true,
    sum = true
  });
});

app.MapPost("/api/change-id", (ChangeIdReq r) =>
{
  NeedKeys();
  var c = Open(r.raw);
  var o = Make(c.Version);
  o.Load(c.Data1, c.Data2);

  uint newId1 = r.newId1 ?? cfg.CardGenMachineSerial;
  uint newId2 = r.newId2 ?? (cfg.CardGenCount + 1);

  if (o is Card_v337 v337)
  {
    v337.Data_1.Id1 = newId1;
    v337.Data_1.Id2 = newId2;
    v337.Data_2.JoinPlayCount = 0;
    v337.Data_2.JoinStarCount = 0;
    v337.Data_2.Ta.Clear();
    for (int i = 0; i < 15; i++)
      v337.Data_2.Ta.Add(new Card_v337.Data2.TA { Car = false, Power = 0, Time = 0 });
  }
  else if (o is Card_v363 v363)
  {
    v363.Data_1.Id1 = newId1;
    v363.Data_1.Id2 = newId2;
    v363.Data_2.JoinPlayCount = 0;
    v363.Data_2.JoinStarCount = 0;
    v363.Data_2.MaxiCoin = 0;
    v363.Data_2.Ta.Clear();
    for (int i = 0; i < 15; i++)
      v363.Data_2.Ta.Add(new Card_v363.Data2.TA { Power = 0, Time = 0 });
  }
  else if (o is Card_v386 v386)
  {
    v386.Data_1.Id1 = newId1;
    v386.Data_1.Id2 = newId2;
    v386.Data_2.JoinPlayCount = 0;
    v386.Data_2.JoinStarCount = 0;
    v386.Data_2.MaxiCoin = 0;
    v386.Data_2.Ta.Clear();
    for (int i = 0; i < 15; i++)
      v386.Data_2.Ta.Add(new Card_v386.Data2.TA { Power = 0, Time = 0 });
  }

  c.SetObject(o);
  c.Write();

  if (r.incrementCount != false)
  {
    cfg.CardGenCount += 1;
    cfg.Save();
  }

  return View(c, o, true, true, cfg.CardGenCount);
});

app.MapPost("/api/convert", (ConvertReq r) =>
{
  NeedKeys();
  var c = Open(r.raw);
  if (!r.ignoreInvalid && (!c.HasCorrectMac || !c.HasCorrectSum))
    throw new Exception("Source card MAC and/or Checksum is invalid! Open it in the editor first or check Ignore validation errors.");

  var o = Make(c.Version);
  o.Load(c.Data1, c.Data2);
  c.SetObject(o);
  c.Write();
  return Results.Json(new
  {
    raw = Convert.ToBase64String(c.RawData),
    version = c.Version.ToString(),
    mac = true,
    sum = true
  });
});

app.MapPost("/api/export", (Req r) =>
{
  var data = Convert.FromBase64String(r.raw!);
  if (!r.split)
    return Results.File(data, "application/octet-stream", "card.bin");

  var ms = new MemoryStream();
  using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
    for (var i = 0; i < 3; i++)
    {
      using var s = zip.CreateEntry($"card.bin.track_{i}").Open();
      s.Write(data.Skip(i * 0x45).Take(0x45).ToArray());
    }
  return Results.File(ms.ToArray(), "application/zip", "card_tracks.zip");
});

string Hex(string b) => string.IsNullOrEmpty(b) ? "" : Convert.ToHexString(Convert.FromBase64String(b));

app.MapGet("/api/keys", () => new
{
  Data1Key = Hex(cfg.Data1Key),
  Data2KeyTable = Hex(cfg.Data2KeyTable),
  MacKeyTable = Hex(cfg.MacKeyTable),
  PadKeyTable = Hex(cfg.PadKeyTable)
});

app.MapPost("/api/keys", (Dictionary<string, string> k) =>
{
  string B(string n) => Convert.ToBase64String(Convert.FromHexString(string.Concat((k.GetValueOrDefault(n) ?? "").Where(ch => !char.IsWhiteSpace(ch) && ch != '-'))));
  (cfg.Data1Key, cfg.Data2KeyTable, cfg.MacKeyTable, cfg.PadKeyTable) = (B("Data1Key"), B("Data2KeyTable"), B("MacKeyTable"), B("PadKeyTable"));
  cfg.Save();
  return Results.Ok();
});

app.MapPost("/api/extract", async (HttpRequest req) =>
{
  var tmp = Path.GetTempFileName();
  try
  {
    if (req.HasFormContentType)
    {
      var form = await req.ReadFormAsync();
      var file = form.Files.FirstOrDefault() ?? throw new Exception("No file uploaded.");
      await using var fs = File.Create(tmp);
      await file.CopyToAsync(fs);
    }
    else
    {
      var r = await req.ReadFromJsonAsync<Req>();
      if (string.IsNullOrEmpty(r?.raw)) throw new Exception("File data is empty.");
      await File.WriteAllBytesAsync(tmp, Convert.FromBase64String(r.raw));
    }

    using var g = new GameFile(tmp);
    var k = g.GetKeys() ?? throw new Exception("Unrecognized game executable (not a valid MT3/3DX/3DX+ main ELF).");
    return Results.Json(new Dictionary<string, string>
    {
      ["Data1Key"] = Convert.ToHexString(k.Data1Key),
      ["Data2KeyTable"] = Convert.ToHexString(k.Data2KeyTable),
      ["MacKeyTable"] = Convert.ToHexString(k.MacKeyTable),
      ["PadKeyTable"] = Convert.ToHexString(k.PadKeyTable)
    });
  }
  finally { if (File.Exists(tmp)) File.Delete(tmp); }
}).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(300_000_000));

app.MapGet("/api/settings", () => new
{
  cfg.CardGenMachineSerial,
  cfg.CardGenCount,
  cfg.CardReader_BaudRate,
  cfg.CardReader_Parity,
  cfg.CardReader_VerifyWrite,
  cfg.CardEditor_DefaultType,
  cfg.CardEditor_HideUnsupportedCarsWarning,
  cfg.CardEditor_ShowCourseNames,
  hasKeys = !string.IsNullOrEmpty(cfg.Data1Key) && !string.IsNullOrEmpty(cfg.Data2KeyTable) && !string.IsNullOrEmpty(cfg.MacKeyTable),
  hasPadKey = !string.IsNullOrEmpty(cfg.PadKeyTable)
});

app.MapPost("/api/settings", (SettingsReq r) =>
{
  if (r.CardGenMachineSerial.HasValue) cfg.CardGenMachineSerial = r.CardGenMachineSerial.Value;
  if (r.CardGenCount.HasValue) cfg.CardGenCount = r.CardGenCount.Value;
  if (r.CardReader_BaudRate.HasValue) cfg.CardReader_BaudRate = r.CardReader_BaudRate.Value;
  if (!string.IsNullOrEmpty(r.CardReader_Parity)) cfg.CardReader_Parity = r.CardReader_Parity;
  if (r.CardReader_VerifyWrite.HasValue) cfg.CardReader_VerifyWrite = r.CardReader_VerifyWrite.Value;
  if (r.CardEditor_DefaultType.HasValue) cfg.CardEditor_DefaultType = r.CardEditor_DefaultType.Value;
  if (r.CardEditor_HideUnsupportedCarsWarning.HasValue) cfg.CardEditor_HideUnsupportedCarsWarning = r.CardEditor_HideUnsupportedCarsWarning.Value;
  if (r.CardEditor_ShowCourseNames.HasValue) cfg.CardEditor_ShowCourseNames = r.CardEditor_ShowCourseNames.Value;
  cfg.Save();
  return Results.Ok();
});

app.MapPost("/api/settings/reset", () =>
{
  cfg.CardReader_BaudRate = 38400;
  cfg.CardReader_Parity = "even";
  cfg.CardReader_VerifyWrite = true;
  cfg.CardEditor_DefaultType = 0;
  cfg.CardEditor_HideUnsupportedCarsWarning = false;
  cfg.CardEditor_ShowCourseNames = true;
  cfg.Save();
  return Results.Ok();
});

var port = Environment.GetEnvironmentVariable("PORT") ?? "5000";
app.Run($"http://localhost:{port}");

record Req(string? raw, string? version, JsonNode? data1, JsonNode? data2, bool split);
record NameReq(string? name);
record GenReq(string? version, string? name, byte? car, uint? id1, uint? id2, bool? idDevel, bool? isPresentOrSpecial, bool? verUp, bool? incrementCount);
record ChangeIdReq(string raw, uint? newId1, uint? newId2, bool? incrementCount);
record ConvertReq(string raw, bool ignoreInvalid);
record SettingsReq(uint? CardGenMachineSerial, uint? CardGenCount, int? CardReader_BaudRate, string? CardReader_Parity, bool? CardReader_VerifyWrite, int? CardEditor_DefaultType, bool? CardEditor_HideUnsupportedCarsWarning, bool? CardEditor_ShowCourseNames);
