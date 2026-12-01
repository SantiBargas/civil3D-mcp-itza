using System.Text.Json.Nodes;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices.Styles;

namespace Civil3DMcpPlugin;

/// <summary>
/// Creates (StyleBase.CopyAsSibling), edits (DisplayStyle Color/Lineweight/Linetype/Layer/Visible per
/// view and component) and imports (StyleBase.ExportTo from a side database) Civil 3D object and label
/// styles. Every member used here was checked in the AeccDbMgd/AcDbMgd 2026 metadata.
/// </summary>
public static class StyleEditCommands
{
  private const int MaxImportNames = 100;

  private sealed record DisplayView(string View, IReadOnlyList<string> Components, Func<string, DisplayStyle> Get);

  public static Task<object?> CreateStyleAsync(JsonObject? parameters)
  {
    var objectType = PluginRuntime.GetRequiredString(parameters, "objectType");
    var baseStyle = PluginRuntime.GetRequiredString(parameters, "baseStyle");
    var newName = PluginRuntime.GetRequiredString(parameters, "newName");
    var description = PluginRuntime.GetOptionalString(parameters, "description");
    var createLayers = PluginRuntime.GetOptionalBool(parameters, "createLayers") ?? false;
    var display = DisplayEdits(parameters);
    var detail = PluginRuntime.GetOptionalBool(parameters, "detail") ?? false;

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var collection = ObjectStyleIds(civilDoc, objectType);
      var styles = OpenAll(collection, transaction);
      if (styles.Any(style => string.Equals(style.Name, newName, StringComparison.OrdinalIgnoreCase)))
        throw new JsonRpcDispatchException("CIVIL3D.CONFLICT", $"{objectType} style '{newName}' already exists. Nothing was created.");
      var source = styles.FirstOrDefault(style => string.Equals(style.Name, baseStyle, StringComparison.OrdinalIgnoreCase))
        ?? throw ResponseShapes.NotFound($"{objectType} style", baseStyle, styles.Select(style => style.Name));

      var newId = source.CopyAsSibling(newName);
      var created = CivilObjectUtils.GetRequiredObject<StyleBase>(transaction, newId, OpenMode.ForWrite);
      CivilObjectUtils.StampNewStyle(created);
      if (description != null) created.Description = description;
      var changes = ApplyDisplayEdits(created, display, database, transaction, createLayers, "created");

      var result = new Dictionary<string, object?>
      {
        ["objectType"] = objectType,
        ["name"] = created.Name,
        ["baseStyle"] = source.Name,
        ["handle"] = CivilObjectUtils.GetHandle(created),
      };
      AddChangeReport(result, created, display, changes, detail);
      return result;
    });
  }

  // The full display table is large (dozens of components per view); by default only what changed is returned.
  private static void AddChangeReport(
    Dictionary<string, object?> result, StyleBase style, List<JsonObject> display, List<Dictionary<string, object?>> changes, bool detail)
  {
    result["changes"] = changes;
    result["summary"] = new Dictionary<string, object?>
    {
      ["componentsChanged"] = changes.Count,
      ["views"] = changes.Select(change => change["view"]).Distinct().ToList(),
    };
    if (detail) result["display"] = DescribeDisplay(style, ViewsOf(display));
  }

  public static Task<object?> EditStyleAsync(JsonObject? parameters)
  {
    var objectType = PluginRuntime.GetRequiredString(parameters, "objectType");
    var styleName = PluginRuntime.GetRequiredString(parameters, "styleName");
    var description = PluginRuntime.GetOptionalString(parameters, "description");
    var createLayers = PluginRuntime.GetOptionalBool(parameters, "createLayers") ?? false;
    var display = DisplayEdits(parameters);
    if (display.Count == 0 && description == null)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Provide 'display' edits or a 'description'.");
    var detail = PluginRuntime.GetOptionalBool(parameters, "detail") ?? false;

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var styles = OpenAll(ObjectStyleIds(civilDoc, objectType), transaction);
      var target = styles.FirstOrDefault(style => string.Equals(style.Name, styleName, StringComparison.OrdinalIgnoreCase))
        ?? throw ResponseShapes.NotFound($"{objectType} style", styleName, styles.Select(style => style.Name));
      target.UpgradeOpen();
      if (description != null) target.Description = description;
      var changes = ApplyDisplayEdits(target, display, database, transaction, createLayers, "changed");

      var result = new Dictionary<string, object?>
      {
        ["objectType"] = objectType,
        ["name"] = target.Name,
        ["isUsed"] = target.IsUsed,
      };
      AddChangeReport(result, target, display, changes, detail);
      return result;
    });
  }

  public static Task<object?> ImportStylesAsync(JsonObject? parameters)
  {
    var sourcePath = FileBoundary.ResolveImportPath(PluginRuntime.GetRequiredString(parameters, "sourcePath"), ".dwg", ".dwt");
    var objectType = PluginRuntime.GetOptionalString(parameters, "objectType");
    var kind = PluginRuntime.GetOptionalString(parameters, "kind");
    if ((objectType == null) == (kind == null))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Give exactly one of 'objectType' (object styles) or 'kind' (label styles).");
    var styleNames = (PluginRuntime.GetParameter(parameters, "styleNames") as JsonArray)?
      .Select(node => node?.GetValue<string>())
      .Where(name => !string.IsNullOrWhiteSpace(name))
      .Select(name => name!)
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .ToList() ?? new List<string>();
    if (styleNames.Count == 0 || styleNames.Count > MaxImportNames)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"'styleNames' needs between 1 and {MaxImportNames} names.");
    var conflict = (PluginRuntime.GetOptionalString(parameters, "conflict") ?? "skip").ToLowerInvariant();
    var resolver = conflict switch
    {
      "skip" => StyleConflictResolverType.Ignore,
      "overwrite" => StyleConflictResolverType.Override,
      "rename" => StyleConflictResolverType.Rename,
      _ => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Unknown conflict '{conflict}'. Valid: skip, overwrite, rename."),
    };
    var label = kind != null;
    var typeName = label ? $"{kind} label" : objectType!;

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      if (!string.IsNullOrWhiteSpace(database.Filename) &&
          string.Equals(Path.GetFullPath(database.Filename), sourcePath, StringComparison.OrdinalIgnoreCase))
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "sourcePath is the active drawing; open the target drawing and import from this one.");

      var before = NamesIn(StyleIds(civilDoc, objectType, kind), transaction);

      using var source = new Database(false, true);
      source.ReadDwgFile(sourcePath, FileShare.Read, true, string.Empty);
      source.CloseInput(true);
      var sourceCivil = CivilDocument.GetCivilDocument(source);
      using var sourceTransaction = source.TransactionManager.StartTransaction();
      var sourceStyles = OpenAll(StyleIds(sourceCivil, objectType, kind), sourceTransaction);

      var ids = new ObjectIdCollection();
      var exported = new List<string>();
      foreach (var name in styleNames)
      {
        var match = sourceStyles.FirstOrDefault(style => string.Equals(style.Name, name, StringComparison.OrdinalIgnoreCase))
          ?? throw new JsonRpcDispatchException(
            "CIVIL3D.OBJECT_NOT_FOUND",
            $"{typeName} style '{name}' was not found in {Path.GetFileName(sourcePath)}. {ResponseShapes.FormatAvailable(sourceStyles.Select(style => style.Name))} Nothing was imported.");
        ids.Add(match.ObjectId);
        exported.Add(match.Name);
      }

      StyleBase.ExportTo(ids, database, resolver);

      var after = NamesIn(StyleIds(civilDoc, objectType, kind), transaction);
      var existed = exported.Where(name => before.Contains(name)).ToList();
      return new Dictionary<string, object?>
      {
        ["sourcePath"] = sourcePath,
        ["objectType"] = objectType,
        ["kind"] = kind,
        ["conflict"] = conflict,
        ["requested"] = exported,
        ["added"] = after.Where(name => !before.Contains(name)).OrderBy(name => name).ToList(),
        ["alreadyExisted"] = existed,
        ["overwritten"] = resolver == StyleConflictResolverType.Override ? existed : new List<string>(),
        ["skipped"] = resolver == StyleConflictResolverType.Ignore ? existed : new List<string>(),
      };
    });
  }

  public static Dictionary<string, List<Dictionary<string, object?>>> DescribeDisplay(StyleBase style, ISet<string>? onlyViews = null)
  {
    var result = new Dictionary<string, List<Dictionary<string, object?>>>();
    foreach (var view in DisplayViews(style))
    {
      if (onlyViews is { Count: > 0 } && !onlyViews.Contains(view.View)) continue;
      var components = new List<Dictionary<string, object?>>();
      foreach (var component in view.Components)
      {
        DisplayStyle displayStyle;
        try
        {
          displayStyle = view.Get(component);
        }
        catch
        {
          continue;
        }
        components.Add(new Dictionary<string, object?>
        {
          ["component"] = component,
          ["visible"] = Safe(() => (bool?)displayStyle.Visible),
          ["layer"] = Safe(() => displayStyle.Layer),
          ["color"] = Safe(() => DescribeColor(displayStyle.Color)),
          ["lineweight"] = Safe(() => (int?)(int)displayStyle.Lineweight),
          ["linetype"] = Safe(() => displayStyle.Linetype),
          ["linetypeScale"] = Safe(() => (double?)displayStyle.LinetypeScale),
        });
      }
      if (components.Count > 0) result[view.View] = components;
    }
    return result;
  }

  public static string? DescribeColor(Color? color)
  {
    if (color == null) return null;
    if (color.IsByLayer) return "ByLayer";
    if (color.IsByBlock) return "ByBlock";
    if (color.IsByAci) return color.ColorIndex.ToString();
    return $"{color.Red},{color.Green},{color.Blue}";
  }

  // "ByLayer" | "ByBlock" | ACI 0-256 (0 = ByBlock, 256 = ByLayer) | "R,G,B".
  public static Color ParseColor(JsonNode node, string where)
  {
    if (node is JsonValue value && value.TryGetValue<int>(out var index)) return FromIndex(index, where);
    var text = node.GetValue<string>().Trim();
    if (string.Equals(text, "bylayer", StringComparison.OrdinalIgnoreCase)) return Color.FromColorIndex(ColorMethod.ByLayer, 256);
    if (string.Equals(text, "byblock", StringComparison.OrdinalIgnoreCase)) return Color.FromColorIndex(ColorMethod.ByBlock, 0);
    if (int.TryParse(text, out var parsed)) return FromIndex(parsed, where);
    var parts = text.Split(',');
    if (parts.Length == 3 && parts.All(part => byte.TryParse(part.Trim(), out _)))
      return Color.FromRgb(byte.Parse(parts[0].Trim()), byte.Parse(parts[1].Trim()), byte.Parse(parts[2].Trim()));
    throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: color '{text}' is not valid. Use ByLayer, ByBlock, an ACI index 1-255 or \"R,G,B\".");
  }

  private static Color FromIndex(int index, string where) => index switch
  {
    0 => Color.FromColorIndex(ColorMethod.ByBlock, 0),
    256 => Color.FromColorIndex(ColorMethod.ByLayer, 256),
    >= 1 and <= 255 => Color.FromColorIndex(ColorMethod.ByAci, (short)index),
    _ => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: ACI color {index} is out of range (0 ByBlock, 1-255, 256 ByLayer)."),
  };

  public static LineWeight ParseLineweight(int value, string where)
  {
    if (!Enum.IsDefined(typeof(LineWeight), value) || value == (int)LineWeight.ByDIPs)
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"{where}: lineweight {value} is not valid. Use hundredths of mm (0, 5, 9, 13, 15, 18, 20, 25, 30, 35, 40, 50, 53, 60, 70, 80, 90, 100, 106, 120, 140, 158, 200, 211), -1 ByLayer, -2 ByBlock or -3 Default.");
    return (LineWeight)value;
  }

  public static void EnsureLayer(Database database, Transaction transaction, string layer, bool create, string where)
  {
    var table = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
    if (table.Has(layer)) return;
    if (!create)
    {
      var names = new List<string>();
      foreach (ObjectId id in table) names.Add(((LayerTableRecord)transaction.GetObject(id, OpenMode.ForRead)).Name);
      throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"{where}: layer '{layer}' does not exist (set createLayers=true to create it). {ResponseShapes.FormatAvailable(names)}");
    }
    SymbolUtilityServices.ValidateSymbolName(layer, false);
    table.UpgradeOpen();
    var record = new LayerTableRecord { Name = layer };
    table.Add(record);
    transaction.AddNewlyCreatedDBObject(record, true);
  }

  public static void EnsureLinetype(Database database, Transaction transaction, string linetype, string where)
  {
    var table = (LinetypeTable)transaction.GetObject(database.LinetypeTableId, OpenMode.ForRead);
    if (table.Has(linetype)) return;
    var names = new List<string>();
    foreach (ObjectId id in table) names.Add(((LinetypeTableRecord)transaction.GetObject(id, OpenMode.ForRead)).Name);
    throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"{where}: linetype '{linetype}' is not loaded in this drawing. {ResponseShapes.FormatAvailable(names)}");
  }

  public static void EnsureTextStyle(Database database, Transaction transaction, string textStyle, string where)
  {
    var table = (TextStyleTable)transaction.GetObject(database.TextStyleTableId, OpenMode.ForRead);
    if (table.Has(textStyle)) return;
    var names = new List<string>();
    foreach (ObjectId id in table) names.Add(((TextStyleTableRecord)transaction.GetObject(id, OpenMode.ForRead)).Name);
    throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"{where}: text style '{textStyle}' does not exist. {ResponseShapes.FormatAvailable(names)}");
  }

  internal static List<JsonObject> DisplayEdits(JsonObject? parameters) =>
    (PluginRuntime.GetParameter(parameters, "display") as JsonArray)?.OfType<JsonObject>().ToList() ?? new List<JsonObject>();

  private static ISet<string> ViewsOf(List<JsonObject> display) =>
    display.Select(edit => PluginRuntime.GetOptionalString(edit, "view")?.ToLowerInvariant()).Where(view => view != null).Select(view => view!).ToHashSet();

  // Validates every edit before writing so a bad component, layer or linetype leaves the style untouched
  // (the throw also aborts the transaction, which matters for the fresh copy in create).
  internal static List<Dictionary<string, object?>> ApplyDisplayEdits(
    StyleBase style, List<JsonObject> edits, Database database, Transaction transaction, bool createLayers, string verb)
  {
    var views = DisplayViews(style);
    var planned = new List<(DisplayStyle Target, JsonObject Edit, string Where, Dictionary<string, object?> Change)>();
    for (var index = 0; index < edits.Count; index++)
    {
      var edit = edits[index];
      var viewName = PluginRuntime.GetRequiredString(edit, "view").ToLowerInvariant();
      var where = $"display[{index}]";
      var view = views.FirstOrDefault(candidate => candidate.View == viewName)
        ?? throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"{where}: '{style.Name}' has no '{viewName}' display. Views: {(views.Count == 0 ? "none" : string.Join(", ", views.Select(candidate => candidate.View)))}. Nothing was {verb}.");

      var requested = PluginRuntime.GetOptionalString(edit, "component");
      var componentNames = ExpandComponents(requested, view, where, verb);

      var layer = PluginRuntime.GetOptionalString(edit, "layer");
      if (layer != null) EnsureLayer(database, transaction, layer, createLayers, where);
      var linetype = PluginRuntime.GetOptionalString(edit, "linetype");
      if (linetype != null) EnsureLinetype(database, transaction, linetype, where);
      var colorNode = PluginRuntime.GetParameter(edit, "color") as JsonNode;
      if (colorNode != null) ParseColor(colorNode, where);
      var lineweight = PluginRuntime.GetOptionalInt(edit, "lineweight");
      if (lineweight.HasValue) ParseLineweight(lineweight.Value, where);
      var scale = PluginRuntime.GetOptionalDouble(edit, "linetypeScale");
      if (scale is <= 0) throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: linetypeScale must be positive.");

      foreach (var componentName in componentNames)
      {
        var target = view.Get(componentName);
        planned.Add((target, edit, where, new Dictionary<string, object?> { ["view"] = view.View, ["component"] = componentName }));
      }
    }

    foreach (var (target, edit, where, change) in planned)
    {
      try
      {
        var visible = PluginRuntime.GetOptionalBool(edit, "visible");
        if (visible.HasValue) { target.Visible = visible.Value; change["visible"] = visible.Value; }
        var layer = PluginRuntime.GetOptionalString(edit, "layer");
        if (layer != null) { target.Layer = layer; change["layer"] = layer; }
        if (PluginRuntime.GetParameter(edit, "color") is JsonNode colorNode)
        {
          target.Color = ParseColor(colorNode, where);
          change["color"] = DescribeColor(target.Color);
        }
        var lineweight = PluginRuntime.GetOptionalInt(edit, "lineweight");
        if (lineweight.HasValue) { target.Lineweight = ParseLineweight(lineweight.Value, where); change["lineweight"] = lineweight.Value; }
        var linetype = PluginRuntime.GetOptionalString(edit, "linetype");
        if (linetype != null) { target.Linetype = linetype; change["linetype"] = linetype; }
        var scale = PluginRuntime.GetOptionalDouble(edit, "linetypeScale");
        if (scale.HasValue) { target.LinetypeScale = scale.Value; change["linetypeScale"] = scale.Value; }
      }
      catch (JsonRpcDispatchException)
      {
        throw;
      }
      catch (Exception exception)
      {
        throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"{where} {change["view"]}/{change["component"]} failed: {exception.Message} Nothing was {verb}.");
      }
    }

    return planned.Select(item => item.Change).ToList();
  }

  // "*" (or omitted on a view with a single component) means every component of the view.
  private static List<string> ExpandComponents(string? requested, DisplayView view, string where, string verb)
  {
    if (requested == null)
    {
      if (view.Components.Count == 1) return new List<string> { view.Components[0] };
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"{where}: '{view.View}' needs 'component' (or \"*\" for all). Components: {string.Join(", ", view.Components)}.");
    }
    if (requested.Trim() == "*") return view.Components.ToList();

    var result = new List<string>();
    foreach (var raw in requested.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
      var match = view.Components.FirstOrDefault(name => string.Equals(name, raw, StringComparison.OrdinalIgnoreCase))
        ?? throw new JsonRpcDispatchException(
          "CIVIL3D.OBJECT_NOT_FOUND",
          $"{where}: '{raw}' is not a {view.View} component. Components: {string.Join(", ", view.Components)}. Nothing was {verb}.");
      result.Add(match);
    }
    return result;
  }

  private static DisplayView ByEnum<TEnum>(string view, Func<TEnum, DisplayStyle> get) where TEnum : struct, Enum =>
    new(view, Enum.GetNames<TEnum>(), name => get(Enum.Parse<TEnum>(name, true)));

  private static DisplayView Single(string view, Func<DisplayStyle> get) =>
    new(view, new[] { "Default" }, _ => get());

  // Typed per style class (no reflection): the component enums differ per class and per view.
  private static List<DisplayView> DisplayViews(StyleBase style) => style switch
  {
    SurfaceStyle s => new()
    {
      ByEnum<SurfaceDisplayStyleType>("plan", s.GetDisplayStylePlan),
      ByEnum<SurfaceDisplayStyleType>("model", s.GetDisplayStyleModel),
      Single("section", s.GetDisplayStyleSection),
    },
    AlignmentStyle a => new()
    {
      ByEnum<AlignmentDisplayStyleType>("plan", a.GetDisplayStylePlan),
      ByEnum<AlignmentDisplayStyleType>("model", a.GetDisplayStyleModel),
      Single("section", a.GetDisplayStyleSection),
    },
    ProfileStyle p => new()
    {
      ByEnum<ProfileDisplayStyleProfileType>("profile", p.GetDisplayStyleProfile),
      Single("model", p.GetChain3DDisplayStyleModel),
      Single("section", p.GetProfileMarkerDisplayStyleSection),
    },
    CorridorStyle c => new()
    {
      ByEnum<CorridorDisplayStyleType>("plan", c.GetDisplayStylePlan),
      ByEnum<CorridorDisplayStyleType>("model", c.GetDisplayStyleModel),
    },
    PipeStyle p => new()
    {
      ByEnum<PipeDisplayStylePlanType>("plan", p.GetDisplayStylePlan),
      Single("model", p.GetDisplayStyleModel),
      ByEnum<PipeDisplayStyleProfileType>("profile", p.GetDisplayStyleProfile),
      ByEnum<PipeDisplayStyleSectionType>("section", p.GetDisplayStyleSection),
    },
    StructureStyle s => new()
    {
      ByEnum<StructureDisplayStylePlanType>("plan", s.GetDisplayStylePlan),
      Single("model", s.GetDisplayStyleModel),
      ByEnum<StructureDisplayStyleProfileType>("profile", s.GetDisplayStyleProfile),
      ByEnum<StructureDisplayStyleSectionType>("section", s.GetDisplayStyleSection),
    },
    PointStyle p => new()
    {
      ByEnum<PointDisplayStyleType>("plan", p.GetDisplayStylePlan),
      ByEnum<PointDisplayStyleType>("model", p.GetDisplayStyleModel),
      Single("profile", p.GetDisplayStyleProfile),
      Single("section", p.GetDisplayStyleSection),
    },
    ParcelStyle p => new()
    {
      ByEnum<ParcelDisplayStyleType>("plan", p.GetDisplayStylePlan),
      ByEnum<ParcelDisplayStyleType>("model", p.GetDisplayStyleModel),
      Single("section", p.GetDisplayStyleSection),
    },
    SectionStyle s => new()
    {
      ByEnum<SectionDisplayStyleSectionType>("section", s.GetDisplayStyleSection),
    },
    AssemblyStyle a => new()
    {
      ByEnum<AssemblyDisplayStyleType>("plan", a.GetDisplayStylePlan),
      ByEnum<AssemblyDisplayStyleType>("model", a.GetDisplayStyleModel),
    },
    FeatureLineStyle f => new()
    {
      Single("plan", f.GetFeatureLineDisplayStylePlan),
      Single("model", f.GetFeatureLineDisplayStyleModel),
      ByEnum<FeatureLineDisplayStyleProfileType>("profile", f.GetDisplayStyleProfile),
      Single("section", f.GetSectionMarkerDisplayStyleSection),
    },
    SampleLineStyle s => new()
    {
      ByEnum<SampleLineDisplayStyleType>("plan", s.GetDisplayStylePlan),
      ByEnum<SampleLineDisplayStyleType>("model", s.GetDisplayStyleModel),
    },
    ProfileViewStyle v => new()
    {
      ByEnum<ProfileViewDisplayStyleType>("plan", v.GetDisplayStylePlan),
    },
    Autodesk.Civil.DatabaseServices.Styles.SectionViewStyle v => new()
    {
      ByEnum<SectionViewDisplayStyleType>("plan", v.GetDisplayStylePlan),
    },
    ProfileDataBandStyle b => new() { ByEnum<ProfileDataDisplayStyleType>("plan", b.GetDisplayStylePlan) },
    VerticalGeometryBandStyle b => new() { ByEnum<VerticalGeometryDisplayStyleType>("plan", b.GetDisplayStylePlan) },
    HorizontalGeometryBandStyle b => new() { ByEnum<HorizontalGeometryDisplayStyleType>("plan", b.GetDisplayStylePlan) },
    SuperelevationDataBandStyle b => new() { ByEnum<SuperelevationDataDisplayStyleType>("plan", b.GetDisplayStylePlan) },
    SectionalDataBandStyle b => new() { ByEnum<SectionalDataDisplayStyleType>("plan", b.GetDisplayStylePlan) },
    PipeNetworkBandStyle b => new() { ByEnum<PipeNetworkDisplayStyleType>("plan", b.GetDisplayStylePlan) },
    SectionDataBandStyle b => new() { ByEnum<SectionDataDisplayStyleType>("plan", b.GetDisplayStylePlan) },
    SectionSegmentBandStyle b => new() { ByEnum<SectionSegmentDisplayStyleType>("plan", b.GetDisplayStylePlan) },
    _ => new(),
  };

  public static IEnumerable<ObjectId> ObjectStyleIds(CivilDocument civilDoc, string objectType)
  {
    var styles = civilDoc.Styles;
    return objectType.ToLowerInvariant() switch
    {
      "surface" => styles.SurfaceStyles.Cast<ObjectId>(),
      "alignment" => styles.AlignmentStyles.Cast<ObjectId>(),
      "profile" => styles.ProfileStyles.Cast<ObjectId>(),
      "corridor" => styles.CorridorStyles.Cast<ObjectId>(),
      "pipe" => styles.PipeStyles.Cast<ObjectId>(),
      "structure" => styles.StructureStyles.Cast<ObjectId>(),
      "point" => styles.PointStyles.Cast<ObjectId>(),
      "section" => styles.SectionStyles.Cast<ObjectId>(),
      "assembly" => styles.AssemblyStyles.Cast<ObjectId>(),
      "parcel" => styles.ParcelStyles.Cast<ObjectId>(),
      "feature_line" => styles.FeatureLineStyles.Cast<ObjectId>(),
      "sample_line" => styles.SampleLineStyles.Cast<ObjectId>(),
      "profile_view" => styles.ProfileViewStyles.Cast<ObjectId>(),
      "section_view" => styles.SectionViewStyles.Cast<ObjectId>(),
      "band_profile_data" => styles.BandStyles.ProfileViewProfileDataBandStyles.Cast<ObjectId>(),
      "band_vertical_geometry" => styles.BandStyles.ProfileViewVerticalGeometryBandStyles.Cast<ObjectId>(),
      "band_horizontal_geometry" => styles.BandStyles.ProfileViewHorizontalGeometryBandStyles.Cast<ObjectId>(),
      "band_superelevation" => styles.BandStyles.ProfileViewSuperElevationBandStyles.Cast<ObjectId>(),
      "band_sectional_data" => styles.BandStyles.ProfileViewSectionalDataBandStyles.Cast<ObjectId>(),
      "band_pipe_network" => styles.BandStyles.ProfileViewPipeNetworkBandStyles.Cast<ObjectId>(),
      "band_section_data" => styles.BandStyles.SectionViewSectionDataBandStyles.Cast<ObjectId>(),
      "band_section_segment" => styles.BandStyles.SectionViewSegmentsBandStyles.Cast<ObjectId>(),
      "profile_view_band_set" => styles.ProfileViewBandSetStyles.Cast<ObjectId>(),
      "section_view_band_set" => styles.SectionViewBandSetStyles.Cast<ObjectId>(),
      "alignment_label_set" => styles.LabelSetStyles.AlignmentLabelSetStyles.Cast<ObjectId>(),
      "profile_label_set" => styles.LabelSetStyles.ProfileLabelSetStyles.Cast<ObjectId>(),
      _ => throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"Unsupported style object type '{objectType}'. Valid values: {string.Join(", ", ObjectTypes)}."),
    };
  }

  public static readonly IReadOnlyList<string> ObjectTypes = new[]
  {
    "surface", "alignment", "profile", "corridor", "pipe", "structure", "point", "section", "assembly", "parcel",
    "feature_line", "sample_line", "profile_view", "section_view",
    "band_profile_data", "band_vertical_geometry", "band_horizontal_geometry", "band_superelevation",
    "band_sectional_data", "band_pipe_network", "band_section_data", "band_section_segment",
    "profile_view_band_set", "section_view_band_set", "alignment_label_set", "profile_label_set",
  };

  private static IEnumerable<ObjectId> StyleIds(CivilDocument civilDoc, string? objectType, string? kind)
  {
    if (objectType != null) return ObjectStyleIds(civilDoc, objectType);
    var collection = LabelBatchCommands.GetTypedLabelStyles(civilDoc, kind!)
      ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"No label style collection for '{kind}'.");
    return collection.Cast<ObjectId>();
  }

  internal static List<StyleBase> OpenAll(IEnumerable<ObjectId> ids, Transaction transaction) =>
    ids.Select(id => CivilObjectUtils.GetRequiredObject<StyleBase>(transaction, id, OpenMode.ForRead)).ToList();

  private static HashSet<string> NamesIn(IEnumerable<ObjectId> ids, Transaction transaction) =>
    OpenAll(ids, transaction).Select(style => style.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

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
