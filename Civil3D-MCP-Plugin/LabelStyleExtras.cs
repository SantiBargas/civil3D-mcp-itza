using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil;
using Autodesk.Civil.DatabaseServices.Styles;

namespace Civil3DMcpPlugin;

/// <summary>
/// Label style settings beyond the components: dragged state (LabelStyleBase.DraggedStateComponents), leader
/// (LabelStyleBase.Leader), text borders (LabelStyleTextComponent.Border) and the decimal character of the
/// field codes. Every member was checked in the AeccDbMgd 2026 metadata.
/// </summary>
public sealed class LabelStyleExtras
{
  private static readonly Regex FieldCode = new(@"<\[(?<name>[^\]\(]*)\((?<format>[^)]*)\)\]>", RegexOptions.Compiled);

  public JsonObject? DraggedState { get; }
  public JsonObject? Leader { get; }
  public string? DecimalSeparator { get; }

  private LabelStyleExtras(JsonObject? draggedState, JsonObject? leader, string? decimalSeparator)
  {
    DraggedState = draggedState;
    Leader = leader;
    DecimalSeparator = decimalSeparator;
  }

  public bool IsEmpty => DraggedState == null && Leader == null && DecimalSeparator == null;

  public static LabelStyleExtras Read(JsonObject? draggedState, JsonObject? leader, string? decimalSeparator)
  {
    if (decimalSeparator != null) DecimalToken(decimalSeparator);
    return new LabelStyleExtras(draggedState, leader, decimalSeparator);
  }

  // Returns the number of field codes whose decimal character changed (null when not requested).
  public int? Apply(LabelStyle style, Database database, Transaction transaction, string verb)
  {
    try
    {
      if (DraggedState != null) ApplyDraggedState(style.Properties.DraggedStateComponents, DraggedState, database, transaction);
      if (Leader != null) ApplyLeader(style.Properties.Leader, Leader, database, transaction);
      return DecimalSeparator == null ? null : SetDecimalSeparator(style, transaction, DecimalSeparator);
    }
    catch (JsonRpcDispatchException)
    {
      throw;
    }
    catch (Exception exception)
    {
      throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"Label style '{style.Name}': {exception.Message} Nothing was {verb}.");
    }
  }

  // Civil 3D field codes carry the decimal character as a format token: AP = period, AC = comma
  // (checked live on 10-13 with the ITZA parcel styles).
  public static int SetDecimalSeparator(LabelStyle style, Transaction transaction, string separator)
  {
    var token = DecimalToken(separator);
    var changed = 0;
    foreach (LabelStyleComponentType type in new[] { LabelStyleComponentType.Text, LabelStyleComponentType.TextForEach, LabelStyleComponentType.ReferenceText })
    {
      ObjectIdCollection ids;
      try
      {
        if (!style.IsSupportedComponent(type)) continue;
        ids = style.GetComponents(type);
      }
      catch
      {
        continue;
      }
      foreach (ObjectId id in ids)
      {
        var component = CivilObjectUtils.GetRequiredObject<LabelStyleComponent>(transaction, id, OpenMode.ForWrite);
        var contents = component switch
        {
          LabelStyleTextComponent text => text.Text.Contents,
          LabelStyleTextForEachComponent forEach => forEach.Text.Contents,
          LabelStyleReferenceTextComponent reference => reference.Text.Contents,
          _ => null,
        };
        if (contents == null) continue;
        var (updated, count) = ReplaceDecimalToken(contents.Value, token);
        if (count == 0) continue;
        contents.Value = updated;
        changed += count;
      }
    }
    return changed;
  }

  public static (string Text, int Changed) ReplaceDecimalToken(string contents, string token)
  {
    var changed = 0;
    var result = FieldCode.Replace(contents, match =>
    {
      var parts = match.Groups["format"].Value.Split('|');
      for (var index = 0; index < parts.Length; index++)
      {
        if ((parts[index] == "AP" || parts[index] == "AC") && parts[index] != token)
        {
          parts[index] = token;
          changed++;
        }
      }
      return $"<[{match.Groups["name"].Value}({string.Join("|", parts)})]>";
    });
    return (result, changed);
  }

  private static string DecimalToken(string separator) => separator.ToLowerInvariant() switch
  {
    "comma" => "AC",
    "period" => "AP",
    _ => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"decimalSeparator '{separator}' is not valid. Valid: comma, period."),
  };

  private static void ApplyDraggedState(LabelStyleBase.BaseDraggedStateComponents target, JsonObject spec, Database database, Transaction transaction)
  {
    const string where = "draggedState";
    if (PluginRuntime.GetParameter(spec, "color") is JsonNode color) target.Color.Value = StyleEditCommands.ParseColor(color, where);
    var lineweight = PluginRuntime.GetOptionalInt(spec, "lineweight");
    if (lineweight.HasValue) target.Lineweight.Value = StyleEditCommands.ParseLineweight(lineweight.Value, where);
    var linetype = PluginRuntime.GetOptionalString(spec, "linetype");
    if (linetype != null)
    {
      StyleEditCommands.EnsureLinetype(database, transaction, linetype, where);
      target.Linetype.Value = linetype;
    }
    var textHeight = PluginRuntime.GetOptionalDouble(spec, "textHeight");
    if (textHeight.HasValue) target.TextHeight.Value = Positive(textHeight.Value, $"{where}.textHeight");
    var maxTextWidth = PluginRuntime.GetOptionalDouble(spec, "maxTextWidth");
    if (maxTextWidth.HasValue) target.MaxTextWidth.Value = maxTextWidth.Value;
    var gap = PluginRuntime.GetOptionalDouble(spec, "gap");
    if (gap.HasValue) target.Gap.Value = gap.Value;
    var mask = PluginRuntime.GetOptionalBool(spec, "backgroundMask");
    if (mask.HasValue) target.UseBackgroundMask.Value = mask.Value;
    var borderVisible = PluginRuntime.GetOptionalBool(spec, "borderVisible");
    if (borderVisible.HasValue) target.BorderVisibility.Value = borderVisible.Value;
    var borderType = PluginRuntime.GetOptionalString(spec, "borderType");
    if (borderType != null) target.BorderType.Value = ParseBorderType(borderType, $"{where}.borderType");
    var attachment = PluginRuntime.GetOptionalString(spec, "leaderAttachment");
    if (attachment != null) target.LeaderAttachment.Value = ParseAttachment(attachment);
    var justification = PluginRuntime.GetOptionalBool(spec, "leaderJustification");
    if (justification.HasValue) target.LeaderJustification.Value = justification.Value;
    var displayAs = PluginRuntime.GetOptionalString(spec, "displayAs");
    if (displayAs != null)
    {
      target.DisplayType.Value = displayAs.ToLowerInvariant() switch
      {
        "composed" => LabelContentDisplayType.Composed,
        "stacked" => LabelContentDisplayType.StackedText,
        _ => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}.displayAs '{displayAs}' is not valid. Valid: composed, stacked."),
      };
    }
  }

  private static void ApplyLeader(LabelStyleBase.BaseLeader target, JsonObject spec, Database database, Transaction transaction)
  {
    const string where = "leader";
    var visible = PluginRuntime.GetOptionalBool(spec, "visible");
    if (visible.HasValue) target.Visibility.Value = visible.Value;
    if (PluginRuntime.GetParameter(spec, "color") is JsonNode color) target.Color.Value = StyleEditCommands.ParseColor(color, where);
    var lineweight = PluginRuntime.GetOptionalInt(spec, "lineweight");
    if (lineweight.HasValue) target.Lineweight.Value = StyleEditCommands.ParseLineweight(lineweight.Value, where);
    var linetype = PluginRuntime.GetOptionalString(spec, "linetype");
    if (linetype != null)
    {
      StyleEditCommands.EnsureLinetype(database, transaction, linetype, where);
      target.Linetype.Value = linetype;
    }
    var shape = PluginRuntime.GetOptionalString(spec, "shape");
    if (shape != null)
    {
      target.Shape.Value = shape.ToLowerInvariant() switch
      {
        "straight" => LeaderShapeType.Straight,
        "spline" => LeaderShapeType.Spline,
        _ => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"leader.shape '{shape}' is not valid. Valid: straight, spline."),
      };
    }
    var arrowheadStyle = PluginRuntime.GetOptionalString(spec, "arrowheadStyle");
    if (arrowheadStyle != null) target.ArrowheadStyle.Value = arrowheadStyle;
    var arrowheadSize = PluginRuntime.GetOptionalDouble(spec, "arrowheadSize");
    if (arrowheadSize.HasValue) target.ArrowheadSize.Value = Positive(arrowheadSize.Value, "leader.arrowheadSize");
  }

  public static void ApplyBorder(LabelStyleTextComponent.StyleBorder target, JsonObject spec, string where)
  {
    var visible = PluginRuntime.GetOptionalBool(spec, "visible");
    if (visible.HasValue) target.Visible.Value = visible.Value;
    var type = PluginRuntime.GetOptionalString(spec, "type");
    if (type != null) target.BorderType.Value = ParseBorderType(type, $"{where}.type");
    var mask = PluginRuntime.GetOptionalBool(spec, "backgroundMask");
    if (mask.HasValue) target.BackgroundMask.Value = mask.Value;
    var gap = PluginRuntime.GetOptionalDouble(spec, "gap");
    if (gap.HasValue) target.Gap.Value = gap.Value;
    if (PluginRuntime.GetParameter(spec, "color") is JsonNode color) target.Color.Value = StyleEditCommands.ParseColor(color, where);
    var lineweight = PluginRuntime.GetOptionalInt(spec, "lineweight");
    if (lineweight.HasValue) target.Lineweight.Value = StyleEditCommands.ParseLineweight(lineweight.Value, where);
  }

  public static Dictionary<string, object?> DescribeBorder(LabelStyleTextComponent.StyleBorder border) => new()
  {
    ["visible"] = Safe(() => (bool?)border.Visible.Value),
    ["type"] = Safe(() => border.BorderType.Value.ToString()),
    ["backgroundMask"] = Safe(() => (bool?)border.BackgroundMask.Value),
    ["gap"] = Safe(() => (double?)border.Gap.Value),
    ["color"] = Safe(() => StyleEditCommands.DescribeColor(border.Color.Value)),
    ["lineweight"] = Safe(() => (int?)(int)border.Lineweight.Value),
  };

  public static Dictionary<string, object?>? DescribeLeader(LabelStyle style)
  {
    var leader = Safe(() => style.Properties.Leader);
    if (leader == null) return null;
    return new Dictionary<string, object?>
    {
      ["visible"] = Safe(() => (bool?)leader.Visibility.Value),
      ["color"] = Safe(() => StyleEditCommands.DescribeColor(leader.Color.Value)),
      ["lineweight"] = Safe(() => (int?)(int)leader.Lineweight.Value),
      ["linetype"] = Safe(() => leader.Linetype.Value),
      ["shape"] = Safe(() => leader.Shape.Value.ToString()),
      ["arrowheadStyle"] = Safe(() => leader.ArrowheadStyle.Value),
      ["arrowheadSize"] = Safe(() => (double?)leader.ArrowheadSize.Value),
    };
  }

  public static Dictionary<string, object?>? DescribeDraggedState(LabelStyle style)
  {
    var dragged = Safe(() => style.Properties.DraggedStateComponents);
    if (dragged == null) return null;
    return new Dictionary<string, object?>
    {
      ["displayAs"] = Safe(() => dragged.DisplayType.Value == LabelContentDisplayType.StackedText ? "stacked" : "composed"),
      ["color"] = Safe(() => StyleEditCommands.DescribeColor(dragged.Color.Value)),
      ["lineweight"] = Safe(() => (int?)(int)dragged.Lineweight.Value),
      ["linetype"] = Safe(() => dragged.Linetype.Value),
      ["textHeight"] = Safe(() => (double?)dragged.TextHeight.Value),
      ["maxTextWidth"] = Safe(() => (double?)dragged.MaxTextWidth.Value),
      ["gap"] = Safe(() => (double?)dragged.Gap.Value),
      ["backgroundMask"] = Safe(() => (bool?)dragged.UseBackgroundMask.Value),
      ["borderVisible"] = Safe(() => (bool?)dragged.BorderVisibility.Value),
      ["borderType"] = Safe(() => dragged.BorderType.Value.ToString()),
      ["leaderAttachment"] = Safe(() => dragged.LeaderAttachment.Value.ToString()),
      ["leaderJustification"] = Safe(() => (bool?)dragged.LeaderJustification.Value),
    };
  }

  private static TextBorderType ParseBorderType(string value, string where) => value.ToLowerInvariant() switch
  {
    "rectangular" => TextBorderType.Rectangular,
    "rounded_rectangular" => TextBorderType.RoundedRectangular,
    "circular" => TextBorderType.Circular,
    _ => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where} '{value}' is not valid. Valid: rectangular, rounded_rectangular, circular."),
  };

  private static LeaderAttachmentType ParseAttachment(string value) => value.ToLowerInvariant() switch
  {
    "top_of_top_line" => LeaderAttachmentType.LeaderTopOfTopLine,
    "middle_of_top_line" => LeaderAttachmentType.LeaderMiddleOfTopLine,
    "middle" => LeaderAttachmentType.LeaderMiddle,
    "middle_of_bottom_line" => LeaderAttachmentType.LeaderMiddleOfBottomLine,
    "bottom_of_bottom_line" => LeaderAttachmentType.LeaderBottomOfBottomLine,
    _ => throw new JsonRpcDispatchException(
      "CIVIL3D.INVALID_INPUT",
      $"draggedState.leaderAttachment '{value}' is not valid. Valid: top_of_top_line, middle_of_top_line, middle, middle_of_bottom_line, bottom_of_bottom_line."),
  };

  private static double Positive(double value, string where) =>
    value > 0 ? value : throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where} must be positive.");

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
}
