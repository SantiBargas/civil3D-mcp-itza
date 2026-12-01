using System.Text.Json.Nodes;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices.Styles;

namespace Civil3DMcpPlugin;

/// <summary>
/// Reads label-style components and creates new label styles by copying an existing one
/// (StyleBase.CopyAsSibling) and editing its text components (contents, height, offsets,
/// visibility). Verified in the AeccDbMgd 2026 metadata.
/// </summary>
public static class LabelStyleCommands
{
  public static Task<object?> GetLabelStyleAsync(JsonObject? parameters)
  {
    var kind = PluginRuntime.GetRequiredString(parameters, "kind");
    var styleName = PluginRuntime.GetRequiredString(parameters, "styleName");

    return CivilExecution.ReadAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (CivilDocument)civilDocObject;
      var (styleId, name) = LabelBatchCommands.ResolveStyle(civilDoc, transaction, kind, styleName);
      var style = CivilObjectUtils.GetRequiredObject<LabelStyle>(transaction, styleId, OpenMode.ForRead);
      return new Dictionary<string, object?>
      {
        ["kind"] = kind,
        ["name"] = name,
        ["components"] = DescribeComponents(style, transaction),
        ["leader"] = LabelStyleExtras.DescribeLeader(style),
        ["draggedState"] = LabelStyleExtras.DescribeDraggedState(style),
      };
    });
  }

  public static Task<object?> CreateLabelStyleAsync(JsonObject? parameters)
  {
    var kind = PluginRuntime.GetRequiredString(parameters, "kind");
    var baseStyle = PluginRuntime.GetRequiredString(parameters, "baseStyle");
    var newName = PluginRuntime.GetRequiredString(parameters, "newName");
    var components = (PluginRuntime.GetParameter(parameters, "components") as JsonArray)?.OfType<JsonObject>().ToList() ?? new List<JsonObject>();
    var structure = StructureEdits.Read(
      PluginRuntime.GetOptionalString(parameters, "layer"),
      PluginRuntime.GetOptionalString(parameters, "textStyle"),
      PluginRuntime.GetParameter(parameters, "addComponents") as JsonArray,
      PluginRuntime.GetParameter(parameters, "removeComponents") as JsonArray);
    var extras = LabelStyleExtras.Read(
      PluginRuntime.GetParameter(parameters, "draggedState") as JsonObject,
      PluginRuntime.GetParameter(parameters, "leader") as JsonObject,
      PluginRuntime.GetOptionalString(parameters, "decimalSeparator"));

    return CivilExecution.WriteAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (CivilDocument)civilDocObject;
      var collection = LabelBatchCommands.GetTypedLabelStyles(civilDoc, kind)
        ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"No label style collection for '{kind}'.");
      foreach (ObjectId existingId in collection)
      {
        var existing = CivilObjectUtils.GetRequiredObject<LabelStyle>(transaction, existingId, OpenMode.ForRead);
        if (string.Equals(existing.Name, newName, StringComparison.OrdinalIgnoreCase))
          throw new JsonRpcDispatchException("CIVIL3D.CONFLICT", $"Label style '{newName}' ({kind}) already exists.");
      }

      var (baseId, _) = LabelBatchCommands.ResolveStyle(civilDoc, transaction, kind, baseStyle);
      var source = CivilObjectUtils.GetRequiredObject<LabelStyle>(transaction, baseId, OpenMode.ForRead);
      var newId = source.CopyAsSibling(newName);
      var style = CivilObjectUtils.GetRequiredObject<LabelStyle>(transaction, newId, OpenMode.ForWrite);
      CivilObjectUtils.StampNewStyle(style);

      ApplyStructureEdits(style, structure, database, transaction, baseStyle, "created");
      ApplyComponentEdits(style, components, transaction, baseStyle, "created");
      var decimalFields = extras.Apply(style, database, transaction, "created");

      return new Dictionary<string, object?>
      {
        ["kind"] = kind,
        ["name"] = newName,
        ["baseStyle"] = baseStyle,
        ["handle"] = CivilObjectUtils.GetHandle(style),
        ["layer"] = style.Properties.Label.Layer.Value,
        ["textStyle"] = style.Properties.Label.TextStyle.Value,
        ["decimalFieldsChanged"] = decimalFields,
        ["components"] = DescribeComponents(style, transaction),
        ["leader"] = extras.Leader != null ? LabelStyleExtras.DescribeLeader(style) : null,
        ["draggedState"] = extras.DraggedState != null ? LabelStyleExtras.DescribeDraggedState(style) : null,
      };
    });
  }

  public static Task<object?> EditLabelStyleAsync(JsonObject? parameters)
  {
    var kind = PluginRuntime.GetRequiredString(parameters, "kind");
    var styleName = PluginRuntime.GetRequiredString(parameters, "styleName");
    var components = (PluginRuntime.GetParameter(parameters, "components") as JsonArray)?.OfType<JsonObject>().ToList() ?? new List<JsonObject>();
    var structure = StructureEdits.Read(
      PluginRuntime.GetOptionalString(parameters, "layer"),
      PluginRuntime.GetOptionalString(parameters, "textStyle"),
      PluginRuntime.GetParameter(parameters, "addComponents") as JsonArray,
      PluginRuntime.GetParameter(parameters, "removeComponents") as JsonArray);
    var extras = LabelStyleExtras.Read(
      PluginRuntime.GetParameter(parameters, "draggedState") as JsonObject,
      PluginRuntime.GetParameter(parameters, "leader") as JsonObject,
      PluginRuntime.GetOptionalString(parameters, "decimalSeparator"));
    if (components.Count == 0 && structure.IsEmpty && extras.IsEmpty)
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        "Provide components to edit, addComponents, removeComponents, layer, textStyle, draggedState, leader or decimalSeparator.");

    return CivilExecution.WriteAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (CivilDocument)civilDocObject;
      var (styleId, name) = LabelBatchCommands.ResolveStyle(civilDoc, transaction, kind, styleName);
      var style = CivilObjectUtils.GetRequiredObject<LabelStyle>(transaction, styleId, OpenMode.ForWrite);
      ApplyStructureEdits(style, structure, database, transaction, name, "changed");
      ApplyComponentEdits(style, components, transaction, name, "changed");
      var decimalFields = extras.Apply(style, database, transaction, "changed");
      return new Dictionary<string, object?>
      {
        ["kind"] = kind,
        ["name"] = name,
        ["layer"] = style.Properties.Label.Layer.Value,
        ["textStyle"] = style.Properties.Label.TextStyle.Value,
        ["decimalFieldsChanged"] = decimalFields,
        ["components"] = DescribeComponents(style, transaction),
        ["leader"] = extras.Leader != null ? LabelStyleExtras.DescribeLeader(style) : null,
        ["draggedState"] = extras.DraggedState != null ? LabelStyleExtras.DescribeDraggedState(style) : null,
      };
    });
  }

  // Shared by create (on the fresh copy) and edit (in place): components are addressed by name and an
  // unknown name aborts the whole transaction.
  internal static void ApplyComponentEdits(LabelStyle style, List<JsonObject> components, Transaction transaction, string styleName, string verb)
  {
      var byName = AllComponents(style, transaction).ToDictionary(item => item.Name, item => item, StringComparer.OrdinalIgnoreCase);
      for (var index = 0; index < components.Count; index++)
      {
        var spec = components[index];
        var componentName = PluginRuntime.GetRequiredString(spec, "name");
        if (!byName.TryGetValue(componentName, out var entry))
        {
          throw new JsonRpcDispatchException(
            "CIVIL3D.OBJECT_NOT_FOUND",
            $"components[{index}]: '{componentName}' is not a component of '{styleName}'. Components: {string.Join(", ", byName.Keys)}. Nothing was {verb}.");
        }

        var component = CivilObjectUtils.GetRequiredObject<LabelStyleComponent>(transaction, entry.Id, OpenMode.ForWrite);
        try
        {
          var visible = PluginRuntime.GetOptionalBool(spec, "visible");
          if (visible.HasValue) ((dynamic)component).General.Visible.Value = visible.Value;

          var colorNode = PluginRuntime.GetParameter(spec, "color") as JsonNode;
          var color = colorNode == null ? null : StyleEditCommands.ParseColor(colorNode, $"components[{index}]");
          var lineweightValue = PluginRuntime.GetOptionalInt(spec, "lineweight");
          LineWeight? lineweight = lineweightValue.HasValue ? StyleEditCommands.ParseLineweight(lineweightValue.Value, $"components[{index}]") : null;
          if (color != null || lineweight.HasValue) ApplyColorAndLineweight(component, color, lineweight, componentName, entry.Type);

          if (component is LabelStyleTextComponent text)
          {
            var contents = PluginRuntime.GetOptionalString(spec, "contents");
            if (contents != null) text.Text.Contents.Value = contents;
            var height = PluginRuntime.GetOptionalDouble(spec, "height");
            if (height.HasValue) text.Text.Height.Value = height.Value;
            var xOffset = PluginRuntime.GetOptionalDouble(spec, "xOffset");
            if (xOffset.HasValue) text.Text.XOffset.Value = xOffset.Value;
            var yOffset = PluginRuntime.GetOptionalDouble(spec, "yOffset");
            if (yOffset.HasValue) text.Text.YOffset.Value = yOffset.Value;
            var angle = PluginRuntime.GetOptionalDouble(spec, "angle");
            if (angle.HasValue) text.Text.Angle.Value = angle.Value * Math.PI / 180.0;
            var maxWidth = PluginRuntime.GetOptionalDouble(spec, "maxWidth");
            if (maxWidth.HasValue) text.Text.MaxWidth.Value = maxWidth.Value;
            if (PluginRuntime.GetParameter(spec, "border") is JsonObject border)
              LabelStyleExtras.ApplyBorder(text.Border, border, $"components[{index}].border");
          }
          else if (spec.ContainsKey("contents") || spec.ContainsKey("height") || spec.ContainsKey("border"))
          {
            throw new ArgumentException($"'{componentName}' is a {entry.Type} component; only text components take contents/height/border.");
          }
        }
        catch (JsonRpcDispatchException)
        {
          throw;
        }
        catch (Exception exception)
        {
          throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"components[{index}] '{componentName}' failed: {exception.Message} Nothing was {verb}.");
        }
      }

  }

  private sealed record StructureEdits(string? Layer, string? TextStyle, List<(string Name, LabelStyleComponentType Type)> Add, List<string> Remove)
  {
    public bool IsEmpty => Layer == null && TextStyle == null && Add.Count == 0 && Remove.Count == 0;

    public static StructureEdits Read(string? layer, string? textStyle, JsonArray? add, JsonArray? remove)
    {
      var added = new List<(string, LabelStyleComponentType)>();
      foreach (var spec in add?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
      {
        var name = PluginRuntime.GetRequiredString(spec, "name");
        var type = (PluginRuntime.GetOptionalString(spec, "type") ?? "text").ToLowerInvariant() switch
        {
          "text" => LabelStyleComponentType.Text,
          "line" => LabelStyleComponentType.Line,
          "block" => LabelStyleComponentType.Block,
          "tick" => LabelStyleComponentType.Tick,
          "direction_arrow" => LabelStyleComponentType.DirectionArrow,
          var other => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"addComponents '{name}': type '{other}' is not valid. Valid: text, line, block, tick, direction_arrow."),
        };
        added.Add((name, type));
      }
      var removed = remove?.Select(node => node?.GetValue<string>()).Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name!).ToList() ?? new List<string>();
      return new StructureEdits(layer, textStyle, added, removed);
    }
  }

  // Runs before the component edits so a component added here can be filled in the same call.
  private static void ApplyStructureEdits(LabelStyle style, StructureEdits edits, Database database, Transaction transaction, string styleName, string verb)
  {
    if (edits.Layer != null)
    {
      StyleEditCommands.EnsureLayer(database, transaction, edits.Layer, false, "layer");
      style.Properties.Label.Layer.Value = edits.Layer;
    }
    if (edits.TextStyle != null)
    {
      var table = (TextStyleTable)transaction.GetObject(database.TextStyleTableId, OpenMode.ForRead);
      if (!table.Has(edits.TextStyle))
      {
        var names = new List<string>();
        foreach (ObjectId id in table) names.Add(((TextStyleTableRecord)transaction.GetObject(id, OpenMode.ForRead)).Name);
        throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Text style '{edits.TextStyle}' does not exist. {ResponseShapes.FormatAvailable(names)} Nothing was {verb}.");
      }
      style.Properties.Label.TextStyle.Value = edits.TextStyle;
    }

    var existing = AllComponents(style, transaction).Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
    foreach (var name in edits.Remove)
    {
      if (!existing.Remove(name))
        throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"removeComponents: '{name}' is not a component of '{styleName}'. Components: {string.Join(", ", existing)}. Nothing was {verb}.");
      style.RemoveComponent(name);
    }
    foreach (var (name, type) in edits.Add)
    {
      if (existing.Contains(name))
        throw new JsonRpcDispatchException("CIVIL3D.CONFLICT", $"addComponents: '{styleName}' already has a component '{name}'. Nothing was {verb}.");
      if (!style.IsSupportedComponent(type))
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"addComponents: '{styleName}' does not support {type} components. Nothing was {verb}.");
      style.AddComponent(name, type);
      existing.Add(name);
    }
  }

  private static void ApplyColorAndLineweight(LabelStyleComponent component, Autodesk.AutoCAD.Colors.Color? color, LineWeight? lineweight, string componentName, string type)
  {
    switch (component)
    {
      case LabelStyleTextComponent text:
        if (color != null) text.Text.Color.Value = color;
        if (lineweight.HasValue) text.Text.Lineweight.Value = lineweight.Value;
        break;
      case LabelStyleTextForEachComponent forEach:
        if (color != null) forEach.Text.Color.Value = color;
        if (lineweight.HasValue) forEach.Text.Lineweight.Value = lineweight.Value;
        break;
      case LabelStyleReferenceTextComponent reference:
        if (color != null) reference.Text.Color.Value = color;
        if (lineweight.HasValue) reference.Text.Lineweight.Value = lineweight.Value;
        break;
      case LabelStyleLineComponent line:
        if (color != null) line.Line.Color.Value = color;
        if (lineweight.HasValue) line.Line.Lineweight.Value = lineweight.Value;
        break;
      default:
        throw new ArgumentException($"'{componentName}' is a {type} component; color/lineweight apply to text and line components.");
    }
  }

  private static IEnumerable<(string Name, ObjectId Id, string Type)> AllComponents(LabelStyle style, Transaction transaction)
  {
    foreach (LabelStyleComponentType type in Enum.GetValues(typeof(LabelStyleComponentType)))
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
        var component = CivilObjectUtils.GetRequiredObject<LabelStyleComponent>(transaction, id, OpenMode.ForRead);
        yield return (CivilObjectUtils.GetName(component) ?? id.Handle.ToString(), id, type.ToString());
      }
    }
  }

  internal static List<Dictionary<string, object?>> DescribeComponents(LabelStyle style, Transaction transaction)
  {
    var result = new List<Dictionary<string, object?>>();
    foreach (var (name, id, type) in AllComponents(style, transaction))
    {
      var component = CivilObjectUtils.GetRequiredObject<LabelStyleComponent>(transaction, id, OpenMode.ForRead);
      var entry = new Dictionary<string, object?> { ["name"] = name, ["type"] = type };
      try
      {
        entry["visible"] = (bool)((dynamic)component).General.Visible.Value;
      }
      catch
      {
        entry["visible"] = null;
      }
      if (component is LabelStyleTextComponent text)
      {
        entry["contents"] = text.Text.Contents.Value;
        entry["height"] = text.Text.Height.Value;
        entry["xOffset"] = text.Text.XOffset.Value;
        entry["yOffset"] = text.Text.YOffset.Value;
        entry["angle"] = Math.Round(text.Text.Angle.Value * 180.0 / Math.PI, 4);
        entry["anchorComponent"] = text.General.AnchorComponent.Value;
        entry["anchorPoint"] = text.General.AnchorLocation.Value.ToString();
        entry["color"] = StyleEditCommands.DescribeColor(text.Text.Color.Value);
        entry["lineweight"] = (int)text.Text.Lineweight.Value;
        entry["border"] = LabelStyleExtras.DescribeBorder(text.Border);
      }
      else if (component is LabelStyleTextForEachComponent forEach)
      {
        entry["contents"] = forEach.Text.Contents.Value;
        entry["height"] = forEach.Text.Height.Value;
      }
      else if (component is LabelStyleReferenceTextComponent reference)
      {
        entry["contents"] = reference.Text.Contents.Value;
        entry["height"] = reference.Text.Height.Value;
      }
      result.Add(entry);
    }
    return result;
  }
}
