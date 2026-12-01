using System.Text.Json;
using System.Text.Json.Serialization;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil.DatabaseServices.Styles;

namespace Civil3DMcpPlugin;

public static class ResponseShapes
{
  public const int MaxAvailableNames = 20;
  private const int MaxErrorMessageLength = 400;

  public static JsonRpcDispatchException NotFound(string kind, string name, IEnumerable<string?> available)
  {
    return new JsonRpcDispatchException(
      "CIVIL3D.OBJECT_NOT_FOUND",
      $"{kind} '{name}' was not found. {FormatAvailable(available)}");
  }

  public static string FormatAvailable(IEnumerable<string?> available)
  {
    var names = available
      .Where(name => !string.IsNullOrWhiteSpace(name))
      .Select(name => name!)
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .ToList();
    if (names.Count == 0)
    {
      return "Available: none in this drawing.";
    }

    var shown = string.Join(", ", names.Take(MaxAvailableNames));
    return names.Count > MaxAvailableNames
      ? $"Available ({names.Count}, first {MaxAvailableNames}): {shown}, ..."
      : $"Available: {shown}.";
  }

  public static string FormatNearestStation(IEnumerable<double> stations, double requested)
  {
    var list = stations.ToList();
    if (list.Count == 0)
    {
      return "No stations available.";
    }

    var nearest = list.OrderBy(station => Math.Abs(station - requested)).First();
    return $"Nearest: {FormatNumber(nearest)}; range {FormatNumber(list.Min())} to {FormatNumber(list.Max())} ({list.Count} stations).";
  }

  private static string StripDirectories(string message) =>
    System.Text.RegularExpressions.Regex.Replace(message, @"(?:[A-Za-z]:|\\\\[^\\\s'""]+)\\(?:[^\\'""<>|\r\n]+\\)*", "");

  public static string FormatNumber(double value) =>
    value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

  public static (string Code, string Message) DescribeUnexpected(Exception exception, string operation)
  {
    var ex = Civil3DCompatibility.UnwrapInvocationException(exception);
    var detail = OneLine(ex.Message);
    return ex switch
    {
      Autodesk.AutoCAD.Runtime.Exception acad => (
        "CIVIL3D.API_ERROR",
        $"Civil 3D API error in '{operation}' ({acad.ErrorStatus}): {detail} See plugin.log."),
      System.Runtime.InteropServices.COMException com => (
        "CIVIL3D.API_ERROR",
        $"Civil 3D COM error in '{operation}' (0x{com.HResult:X8}): {detail} See plugin.log."),
      ArgumentException or FormatException or InvalidCastException or KeyNotFoundException or JsonException => (
        "CIVIL3D.INVALID_INPUT",
        $"Invalid input for '{operation}' ({ex.GetType().Name}): {detail}"),
      NullReferenceException => (
        "CIVIL3D.INTERNAL_ERROR",
        $"Plugin error in '{operation}' (NullReferenceException): a required parameter may be missing or an object is not available in this drawing. See plugin.log."),
      // The message travels to the model provider: keep the file name, drop the user's directories.
      System.IO.IOException or UnauthorizedAccessException => (
        "CIVIL3D.FILE_IO_ERROR",
        $"File error in '{operation}' ({ex.GetType().Name}): {StripDirectories(detail)} See plugin.log."),
      _ => (
        "CIVIL3D.INTERNAL_ERROR",
        $"Plugin error in '{operation}' ({ex.GetType().Name}): {detail} See plugin.log."),
    };
  }

  public static Dictionary<string, object?> StyleSummary(StyleBase style, string objectType)
  {
    var summary = new Dictionary<string, object?>
    {
      ["name"] = Safe(() => style.Name),
      ["objectType"] = objectType,
      ["handle"] = CivilObjectUtils.GetHandle(style),
      ["description"] = NullIfEmpty(Safe(() => style.Description)),
      ["isUsed"] = Safe(() => (bool?)style.IsUsed),
      ["createdBy"] = NullIfEmpty(Safe(() => style.CreateBy)),
      ["modifiedBy"] = NullIfEmpty(Safe(() => style.ModifiedBy)),
      ["dateCreated"] = NullIfEmpty(Safe(() => style.DateCreated)),
      ["dateModified"] = NullIfEmpty(Safe(() => style.DateModified)),
    };

    switch (style)
    {
      case SurfaceStyle surfaceStyle:
        var contours = Safe(() => surfaceStyle.ContourStyle);
        if (contours != null)
        {
          summary["contours"] = new Dictionary<string, object?>
          {
            ["majorInterval"] = Safe(() => (double?)contours.MajorContourInterval),
            ["minorInterval"] = Safe(() => (double?)contours.MinorContourInterval),
            ["baseElevation"] = Safe(() => (double?)contours.BaseElevationInterval),
          };
        }
        break;
      case PointStyle pointStyle:
        summary["markerType"] = Safe(() => pointStyle.MarkerType.ToString());
        break;
    }

    var display = VisibleDisplayComponents(style);
    if (display.Count > 0)
    {
      summary["visibleComponents"] = display;
    }

    return summary;
  }

  // Each style type exposes GetDisplayStyle{Plan,Model,Profile,Section}(<its own enum>); walking them by
  // reflection covers every style kind without a per-type table of component enums.
  private static Dictionary<string, List<Dictionary<string, object?>>> VisibleDisplayComponents(StyleBase style)
  {
    var result = new Dictionary<string, List<Dictionary<string, object?>>>();
    foreach (var (view, methodName) in new[]
    {
      ("plan", "GetDisplayStylePlan"),
      ("model", "GetDisplayStyleModel"),
      ("profile", "GetDisplayStyleProfile"),
      ("section", "GetDisplayStyleSection"),
    })
    {
      var components = new List<Dictionary<string, object?>>();
      foreach (var (member, value) in Civil3DCompatibility.InvokeForEachEnumMember(style, methodName))
      {
        if (value is DisplayStyle displayStyle && Safe(() => (bool?)displayStyle.Visible) == true)
        {
          components.Add(new Dictionary<string, object?>
          {
            ["component"] = member,
            ["layer"] = Safe(() => displayStyle.Layer),
          });
        }
      }

      if (components.Count > 0)
      {
        result[view] = components;
      }
    }

    return result;
  }

  private static string OneLine(string? message)
  {
    var text = string.Join(" ", (message ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
    if (text.Length == 0)
    {
      return "(no message).";
    }

    if (text.Length > MaxErrorMessageLength)
    {
      text = text[..MaxErrorMessageLength] + "...";
    }

    return text.EndsWith('.') ? text : text + ".";
  }

  private static T? Safe<T>(Func<T?> getter)
  {
    try
    {
      return getter();
    }
    catch
    {
      return default;
    }
  }

  private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

// Rounds every double in plugin responses to 6 decimals and writes NaN/Infinity as null: System.Text.Json
// throws on non-finite numbers, which used to turn a zero-length grade into a generic internal error.
public sealed class RoundingDoubleConverter : JsonConverter<double>
{
  private const int Decimals = 6;

  public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
    reader.GetDouble();

  public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
  {
    if (double.IsNaN(value) || double.IsInfinity(value))
    {
      writer.WriteNullValue();
      return;
    }

    writer.WriteNumberValue(Math.Round(value, Decimals, MidpointRounding.AwayFromZero));
  }
}

public sealed class RoundingSingleConverter : JsonConverter<float>
{
  public override float Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
    reader.GetSingle();

  public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options)
  {
    if (float.IsNaN(value) || float.IsInfinity(value))
    {
      writer.WriteNullValue();
      return;
    }

    writer.WriteNumberValue(Math.Round((double)value, 6, MidpointRounding.AwayFromZero));
  }
}
