using System.Text.Json;
using MT3CardTools.Src.Helpers.Nam;
namespace MT3CardTools.Properties {
  public class Settings {
    static readonly string F = Path.Combine(AppContext.BaseDirectory, "settings.json");
    public static Settings Default { get; } = Load();
    static Settings Load() {
      var s = File.Exists(F) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(F)) ?? new() : new();
      if (s.CardGenMachineSerial == 0) {
        s.CardGenMachineSerial = (uint)NamSerial.GenerateMachineId();
        s.Save();
      }
      return s;
    }
    public string Data1Key { get; set; } = "";
    public string Data2KeyTable { get; set; } = "";
    public string MacKeyTable { get; set; } = "";
    public string PadKeyTable { get; set; } = "";
    public uint CardGenMachineSerial { get; set; }
    public uint CardGenCount { get; set; }
    public int CardReader_BaudRate { get; set; } = 38400;
    public string CardReader_Parity { get; set; } = "even";
    public bool CardReader_VerifyWrite { get; set; } = true;
    public int CardEditor_DefaultType { get; set; } = 0; // 0 = split, 1 = single
    public bool CardEditor_HideUnsupportedCarsWarning { get; set; } = false;
    public bool CardEditor_ShowCourseNames { get; set; } = true;
    public bool UseStackFramesInDebugLog { get; set; }
    public void Save() => File.WriteAllText(F, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
  }
}
namespace MT3CardTools.Src.Logging {
  static class Log {
    public static void Debug(string m) { }
    public static void Info(string m) => Console.WriteLine(m);
    public static void Warning(string m) => Console.WriteLine(m);
    public static void Error(string m) => Console.Error.WriteLine(m);
  }
}
namespace MT3CardTools.Src.Helpers {
  public class ComboBoxItem { public int Id { get; } public string Text { get; } public ComboBoxItem(int id, string text) { Id = id; Text = text; } public override string ToString() => Text; }
}
