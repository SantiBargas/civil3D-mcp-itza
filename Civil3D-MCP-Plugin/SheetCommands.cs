using System.Globalization;
using System.Text.Json.Nodes;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using AcEntity = Autodesk.AutoCAD.DatabaseServices.Entity;

namespace Civil3DMcpPlugin;

/// <summary>
/// Sheets built from AutoCAD layouts: title blocks with attributes, viewports fitted to an object,
/// window, alignment stretch or profile view, and plan/profile sheet series along an alignment.
/// Civil 3D's Create View Frames / Create Sheets exist only as wizards (AeccUiPsCreateViewFrames,
/// AeccUiPsCreateSheets in AeccUiPlanProd.arx, no command-line variant) and ViewFrameGroup /
/// ViewFrame have no creation members in AeccDbMgd 2026, so the plan/profile series is assembled
/// here with twisted viewports. Members verified in the AcDbMgd / AeccDbMgd 2026 metadata.
/// </summary>
public static class SheetCommands
{
  private const int MaxSheetsLimit = 100;
  private const double DefaultMargin = 0.03;

  private sealed record Rect(double X, double Y, double Width, double Height);

  // Model-space area to show: centre, size along the twisted axes, and the twist that makes it horizontal.
  private sealed record ModelFrame(Point2d Center, double Width, double Height, double TwistRadians);

  private sealed record TitleBlockSpec(string BlockName, string? SourcePath, double X, double Y, double Scale, double RotationDegrees, string? Layer, Dictionary<string, string> Attributes);

  // ---------------------------------------------------------------------------------------------
  // getLayout
  // ---------------------------------------------------------------------------------------------

  public static Task<object?> GetLayoutAsync(JsonObject? parameters)
  {
    var layoutName = PluginRuntime.GetRequiredString(parameters, "layoutName");
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var layout = FindLayout(database, transaction, layoutName, OpenMode.ForRead);
      var mmPerUnit = LayoutCommands.MillimetersPerDrawingUnit(database);
      var viewports = new List<Dictionary<string, object?>>();
      foreach (var viewport in ModelViewports(transaction, layout))
      {
        var twist = viewport.TwistAngle;
        var center = viewport.ViewCenter;
        // DCS x-axis points along model angle -twist; the model centre is the target plus the rotated ViewCenter.
        var modelX = viewport.ViewTarget.X + center.X * Math.Cos(-twist) - center.Y * Math.Sin(-twist);
        var modelY = viewport.ViewTarget.Y + center.X * Math.Sin(-twist) + center.Y * Math.Cos(-twist);
        viewports.Add(new Dictionary<string, object?>
        {
          ["handle"] = CivilObjectUtils.GetHandle(viewport),
          ["center"] = new[] { Math.Round(viewport.CenterPoint.X, 3), Math.Round(viewport.CenterPoint.Y, 3) },
          ["width"] = Math.Round(viewport.Width, 3),
          ["height"] = Math.Round(viewport.Height, 3),
          ["scale"] = viewport.CustomScale > 0 ? FormattableString.Invariant($"1:{mmPerUnit / viewport.CustomScale:0.###}") : null,
          ["annotationScale"] = viewport.AnnotationScale?.Name,
          ["twistDegrees"] = Math.Round(twist * 180.0 / Math.PI, 4),
          ["modelCenter"] = new[] { Math.Round(modelX, 3), Math.Round(modelY, 3) },
          ["locked"] = viewport.Locked,
          ["on"] = viewport.On,
          ["frozenLayers"] = viewport.GetFrozenLayers().Count,
        });
      }

      var blocks = new List<Dictionary<string, object?>>();
      var space = CivilObjectUtils.GetRequiredObject<BlockTableRecord>(transaction, layout.BlockTableRecordId, OpenMode.ForRead);
      foreach (ObjectId id in space)
      {
        if (transaction.GetObject(id, OpenMode.ForRead) is not BlockReference reference) continue;
        var attributes = new Dictionary<string, object?>();
        foreach (ObjectId attributeId in reference.AttributeCollection)
        {
          var attribute = CivilObjectUtils.GetRequiredObject<AttributeReference>(transaction, attributeId, OpenMode.ForRead);
          attributes[attribute.Tag] = attribute.TextString;
        }
        blocks.Add(new Dictionary<string, object?>
        {
          ["name"] = BlockName(transaction, reference),
          ["handle"] = CivilObjectUtils.GetHandle(reference),
          ["position"] = new[] { Math.Round(reference.Position.X, 3), Math.Round(reference.Position.Y, 3) },
          ["attributes"] = attributes,
        });
      }

      var result = LayoutCommands.DescribePage(layout);
      result["layoutName"] = layout.LayoutName;
      result["viewports"] = viewports;
      result["blocks"] = blocks;
      return result;
    });
  }

  public static Task<object?> ListLayoutsAsync(JsonObject? parameters)
  {
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var dictionary = (DBDictionary)transaction.GetObject(database.LayoutDictionaryId, OpenMode.ForRead);
      var layouts = new List<Dictionary<string, object?>>();
      foreach (DBDictionaryEntry entry in dictionary)
      {
        var layout = (Layout)transaction.GetObject(entry.Value, OpenMode.ForRead);
        if (layout.ModelType) continue;
        var page = LayoutCommands.DescribePage(layout);
        page["layoutName"] = layout.LayoutName;
        page["tabOrder"] = layout.TabOrder;
        page["viewportCount"] = ModelViewports(transaction, layout).Count();
        layouts.Add(page);
      }

      return new Dictionary<string, object?>
      {
        ["currentLayout"] = LayoutManager.Current.CurrentLayout,
        ["layouts"] = layouts.OrderBy(l => (int)l["tabOrder"]!).ToList(),
      };
    });
  }

  // ---------------------------------------------------------------------------------------------
  // setLayoutTitleBlock
  // ---------------------------------------------------------------------------------------------

  public static Task<object?> SetLayoutTitleBlockAsync(JsonObject? parameters)
  {
    var layoutName = PluginRuntime.GetRequiredString(parameters, "layoutName");
    var spec = ReadTitleBlockSpec(parameters);

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var layout = FindLayout(database, transaction, layoutName, OpenMode.ForRead);
      var (blockId, imported) = EnsureBlockDefinition(database, transaction, spec.BlockName, spec.SourcePath);
      var tags = AvailableTags(transaction, blockId, new[] { layout });
      CheckTags(spec.Attributes.Keys, tags, spec.BlockName);
      var placed = PlaceTitleBlock(database, transaction, layout, blockId, spec, spec.Attributes);
      placed["layoutName"] = layout.LayoutName;
      placed["imported"] = imported;
      placed["availableTags"] = tags;
      return placed;
    });
  }

  private static TitleBlockSpec ReadTitleBlockSpec(JsonObject? spec)
  {
    var sourcePath = PluginRuntime.GetOptionalString(spec, "sourcePath");
    var scale = PluginRuntime.GetOptionalDouble(spec, "scale") ?? 1.0;
    if (scale <= 0) throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Title block scale must be positive.");
    var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    if (PluginRuntime.GetParameter(spec, "attributes") is JsonObject values)
    {
      foreach (var (tag, value) in values)
      {
        attributes[tag] = value is JsonValue scalar && scalar.TryGetValue<string>(out var text) ? text : value?.ToJsonString() ?? string.Empty;
      }
    }
    return new TitleBlockSpec(
      PluginRuntime.GetRequiredString(spec, "blockName"),
      string.IsNullOrWhiteSpace(sourcePath) ? null : FileBoundary.ResolveImportPath(sourcePath, ".dwg", ".dwt"),
      PluginRuntime.GetOptionalDouble(spec, "x") ?? 0.0,
      PluginRuntime.GetOptionalDouble(spec, "y") ?? 0.0,
      scale,
      PluginRuntime.GetOptionalDouble(spec, "rotation") ?? 0.0,
      PluginRuntime.GetOptionalString(spec, "layer"),
      attributes);
  }

  // The block comes from the drawing; if missing, from sourcePath: the block of that name inside it,
  // else the whole drawing inserted as the block (a title-block .dwg).
  private static (ObjectId Id, bool Imported) EnsureBlockDefinition(Database database, Transaction transaction, string blockName, string? sourcePath)
  {
    var blockTable = CivilObjectUtils.GetRequiredObject<BlockTable>(transaction, database.BlockTableId, OpenMode.ForRead);
    if (blockTable.Has(blockName)) return (blockTable[blockName], false);
    if (sourcePath == null)
    {
      var names = new List<string>();
      foreach (ObjectId id in blockTable)
      {
        var record = CivilObjectUtils.GetRequiredObject<BlockTableRecord>(transaction, id, OpenMode.ForRead);
        if (!record.IsLayout && !record.IsAnonymous && !record.IsFromExternalReference) names.Add(record.Name);
      }
      throw new JsonRpcDispatchException(
        "CIVIL3D.OBJECT_NOT_FOUND",
        $"Block '{blockName}' is not defined in the drawing; pass sourcePath (a .dwg with the title block). {ResponseShapes.FormatAvailable(names)}");
    }

    using var source = LayoutCommands.OpenSideDatabase(sourcePath);
    var sourceBlockId = ObjectId.Null;
    using (var sourceTransaction = source.TransactionManager.StartTransaction())
    {
      var sourceTable = (BlockTable)sourceTransaction.GetObject(source.BlockTableId, OpenMode.ForRead);
      if (sourceTable.Has(blockName)) sourceBlockId = sourceTable[blockName];
      sourceTransaction.Commit();
    }

    if (!sourceBlockId.IsNull)
    {
      using var mapping = new IdMapping();
      source.WblockCloneObjects(new ObjectIdCollection { sourceBlockId }, database.BlockTableId, mapping, DuplicateRecordCloning.Ignore, false);
      return (mapping[sourceBlockId].Value, true);
    }
    return (database.Insert(blockName, source, true), true);
  }

  private static List<string> AvailableTags(Transaction transaction, ObjectId blockId, IEnumerable<Layout> layouts)
  {
    var tags = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
    var definition = CivilObjectUtils.GetRequiredObject<BlockTableRecord>(transaction, blockId, OpenMode.ForRead);
    foreach (ObjectId id in definition)
    {
      if (transaction.GetObject(id, OpenMode.ForRead) is AttributeDefinition attribute && !attribute.Constant) tags.Add(attribute.Tag);
    }
    foreach (var layout in layouts)
    {
      foreach (var reference in ReferencesOf(transaction, layout, blockId))
      {
        foreach (ObjectId id in reference.AttributeCollection)
        {
          tags.Add(CivilObjectUtils.GetRequiredObject<AttributeReference>(transaction, id, OpenMode.ForRead).Tag);
        }
      }
    }
    return tags.ToList();
  }

  private static void CheckTags(IEnumerable<string> requested, IReadOnlyCollection<string> available, string blockName)
  {
    var unknown = requested.Where(tag => !available.Contains(tag, StringComparer.OrdinalIgnoreCase)).ToList();
    if (unknown.Count > 0)
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"Block '{blockName}' has no attribute {string.Join(", ", unknown)}. Tags: {(available.Count == 0 ? "none" : string.Join(", ", available))}. Nothing was changed.");
    }
  }

  private static List<BlockReference> ReferencesOf(Transaction transaction, Layout layout, ObjectId blockId)
  {
    var references = new List<BlockReference>();
    var space = CivilObjectUtils.GetRequiredObject<BlockTableRecord>(transaction, layout.BlockTableRecordId, OpenMode.ForRead);
    foreach (ObjectId id in space)
    {
      if (transaction.GetObject(id, OpenMode.ForRead) is BlockReference reference
        && (reference.IsDynamicBlock ? reference.DynamicBlockTableRecord : reference.BlockTableRecord) == blockId)
        references.Add(reference);
    }
    return references;
  }

  // Fills the attributes of every reference of the block in the layout; inserts one when there is none.
  private static Dictionary<string, object?> PlaceTitleBlock(Database database, Transaction transaction, Layout layout, ObjectId blockId, TitleBlockSpec spec, IReadOnlyDictionary<string, string> values)
  {
    var references = ReferencesOf(transaction, layout, blockId);
    var inserted = false;
    if (references.Count == 0)
    {
      var space = CivilObjectUtils.GetRequiredObject<BlockTableRecord>(transaction, layout.BlockTableRecordId, OpenMode.ForWrite);
      var definition = CivilObjectUtils.GetRequiredObject<BlockTableRecord>(transaction, blockId, OpenMode.ForRead);
      var reference = new BlockReference(new Point3d(spec.X, spec.Y, 0.0), blockId)
      {
        Rotation = spec.RotationDegrees * Math.PI / 180.0,
        ScaleFactors = new Scale3d(spec.Scale),
      };
      if (!string.IsNullOrWhiteSpace(spec.Layer)) reference.LayerId = LookupUtils.GetLayerId(database, transaction, spec.Layer);
      space.AppendEntity(reference);
      transaction.AddNewlyCreatedDBObject(reference, true);
      foreach (ObjectId id in definition)
      {
        if (transaction.GetObject(id, OpenMode.ForRead) is not AttributeDefinition attributeDefinition || attributeDefinition.Constant) continue;
        var attribute = new AttributeReference();
        attribute.SetAttributeFromBlock(attributeDefinition, reference.BlockTransform);
        reference.AttributeCollection.AppendAttribute(attribute);
        transaction.AddNewlyCreatedDBObject(attribute, true);
      }
      references.Add(reference);
      inserted = true;
    }

    var filled = new Dictionary<string, object?>();
    foreach (var reference in references)
    {
      foreach (ObjectId id in reference.AttributeCollection)
      {
        var attribute = CivilObjectUtils.GetRequiredObject<AttributeReference>(transaction, id, OpenMode.ForWrite);
        if (!values.TryGetValue(attribute.Tag, out var value)) continue;
        attribute.TextString = value;
        if (!attribute.IsMTextAttribute && (attribute.HorizontalMode != TextHorizontalMode.TextLeft || attribute.VerticalMode != TextVerticalMode.TextBase))
          attribute.AdjustAlignment(database);
        filled[attribute.Tag] = value;
      }
    }

    return new Dictionary<string, object?>
    {
      ["blockName"] = spec.BlockName,
      ["handles"] = references.Select(CivilObjectUtils.GetHandle).ToList(),
      ["inserted"] = inserted,
      ["attributes"] = filled,
    };
  }

  // ---------------------------------------------------------------------------------------------
  // addLayoutViewport
  // ---------------------------------------------------------------------------------------------

  public static Task<object?> AddLayoutViewportAsync(JsonObject? parameters)
  {
    var layoutName = PluginRuntime.GetRequiredString(parameters, "layoutName");
    var rect = new Rect(
      PluginRuntime.GetRequiredDouble(parameters, "x"),
      PluginRuntime.GetRequiredDouble(parameters, "y"),
      PluginRuntime.GetRequiredDouble(parameters, "width"),
      PluginRuntime.GetRequiredDouble(parameters, "height"));
    if (rect.Width <= 0 || rect.Height <= 0) throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "width and height must be positive (mm of paper).");
    var handle = PluginRuntime.GetOptionalString(parameters, "handle");
    var window = PluginRuntime.GetParameter(parameters, "window") as JsonObject;
    var alignmentName = PluginRuntime.GetOptionalString(parameters, "alignmentName");
    var profileViewName = PluginRuntime.GetOptionalString(parameters, "profileViewName");
    var targets = new[] { handle != null, window != null, alignmentName != null, profileViewName != null }.Count(given => given);
    if (targets != 1)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Give exactly one target: handle, window, alignmentName or profileViewName.");
    var startStation = PluginRuntime.GetOptionalDouble(parameters, "startStation");
    var endStation = PluginRuntime.GetOptionalDouble(parameters, "endStation");
    var rotate = PluginRuntime.GetOptionalBool(parameters, "rotate") ?? true;
    var twistDegrees = PluginRuntime.GetOptionalDouble(parameters, "twistDegrees");
    var scale = PluginRuntime.GetOptionalDouble(parameters, "scale");
    var margin = ReadMargin(parameters);
    var frozenLayers = LayoutCommands.ReadNames(parameters, "frozenLayers");
    var locked = PluginRuntime.GetOptionalBool(parameters, "locked") ?? true;
    var annotationScale = PluginRuntime.GetOptionalString(parameters, "annotationScale");
    if (scale is <= 0) throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "scale must be positive (e.g. 1000 for 1:1000).");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var layout = FindLayout(database, transaction, layoutName, OpenMode.ForRead);
      string target;
      ModelFrame frame;
      if (handle != null)
      {
        var entity = CivilObjectUtils.GetRequiredObject<AcEntity>(transaction, AlignmentProfileHelpers.ResolveHandle(database, handle), OpenMode.ForRead);
        frame = FrameOfExtents(entity.GeometricExtents, 0.0);
        target = $"{entity.GetType().Name} {handle}";
      }
      else if (window != null)
      {
        var minX = PluginRuntime.GetRequiredDouble(window, "minX");
        var minY = PluginRuntime.GetRequiredDouble(window, "minY");
        var maxX = PluginRuntime.GetRequiredDouble(window, "maxX");
        var maxY = PluginRuntime.GetRequiredDouble(window, "maxY");
        if (maxX <= minX || maxY <= minY) throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "window needs maxX > minX and maxY > minY.");
        frame = new ModelFrame(new Point2d((minX + maxX) / 2.0, (minY + maxY) / 2.0), maxX - minX, maxY - minY, 0.0);
        target = "window";
      }
      else if (alignmentName != null)
      {
        var alignment = FindAlignment(civilDoc, transaction, alignmentName);
        var (from, to) = StationRange(alignment, startStation, endStation);
        frame = AlignmentFrame(alignment, from, to, rotate);
        target = $"alignment '{alignment.Name}' {FormatStation(from)} - {FormatStation(to)}";
      }
      else
      {
        var view = FindProfileView(civilDoc, transaction, null, profileViewName);
        frame = ProfileFrame(view, startStation, endStation, null);
        target = $"profile view '{view.Name}'";
      }
      if (twistDegrees.HasValue && alignmentName == null) frame = frame with { TwistRadians = -twistDegrees.Value * Math.PI / 180.0 };

      var mmPerUnit = LayoutCommands.MillimetersPerDrawingUnit(database);
      var required = RequiredDenominator(frame, rect, mmPerUnit, margin);
      var denominator = scale ?? ChooseDenominator(database, required);
      var layoutManager = LayoutManager.Current;
      var previousLayout = layoutManager.CurrentLayout;
      layoutManager.CurrentLayout = layout.LayoutName;
      var placement = new LayoutCommands.ViewportPlacement(rect.X, rect.Y, rect.Width, rect.Height, frame.Center, denominator, -frame.TwistRadians, frozenLayers, locked, annotationScale);
      Dictionary<string, object?> created;
      try
      {
        created = LayoutCommands.AddViewport(database, transaction, layout, placement);
      }
      finally
      {
        layoutManager.CurrentLayout = previousLayout;
      }
      created["layoutName"] = layout.LayoutName;
      created["target"] = target;
      created["requiredScale"] = FormattableString.Invariant($"1:{required:0.#}");
      created["fits"] = denominator >= required - 1e-6;
      return created;
    });
  }

  private static double ReadMargin(JsonObject? parameters)
  {
    var margin = PluginRuntime.GetOptionalDouble(parameters, "margin") ?? DefaultMargin;
    if (margin < 0 || margin >= 0.45) throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "margin is a fraction of the viewport per side, between 0 and 0.45.");
    return margin;
  }

  // Smallest N (1:N) at which the frame fits the viewport, leaving the margin on each side.
  private static double RequiredDenominator(ModelFrame frame, Rect rect, double mmPerUnit, double margin)
  {
    var usable = 1.0 - 2.0 * margin;
    return Math.Max(frame.Width * mmPerUnit / (rect.Width * usable), frame.Height * mmPerUnit / (rect.Height * usable));
  }

  private static double ChooseDenominator(Database database, double required)
  {
    var available = LayoutCommands.AvailableScaleDenominators(database);
    foreach (var denominator in available)
    {
      if (denominator >= required - 1e-6) return denominator;
    }
    throw new JsonRpcDispatchException(
      "CIVIL3D.INVALID_INPUT",
      FormattableString.Invariant($"The target needs at least 1:{required:0} and the drawing's largest annotation scale is 1:{(available.Count == 0 ? 0 : available[^1]):0}; pass scale or a bigger viewport. Nothing was changed."));
  }

  private static ModelFrame FrameOfExtents(Extents3d extents, double twist)
    => new(new Point2d((extents.MinPoint.X + extents.MaxPoint.X) / 2.0, (extents.MinPoint.Y + extents.MaxPoint.Y) / 2.0), extents.MaxPoint.X - extents.MinPoint.X, extents.MaxPoint.Y - extents.MinPoint.Y, twist);

  // Samples the centreline and fits the box in the frame turned to the stretch's chord, so the
  // stretch reads left to right in increasing stations.
  private static ModelFrame AlignmentFrame(Alignment alignment, double from, double to, bool rotate)
  {
    const int samples = 64;
    var points = new List<Point2d>(samples + 1);
    for (var i = 0; i <= samples; i++)
    {
      var station = from + (to - from) * i / samples;
      double easting = 0, northing = 0;
      alignment.PointLocation(station, 0.0, ref easting, ref northing);
      points.Add(new Point2d(easting, northing));
    }
    var chord = points[^1] - points[0];
    var angle = rotate && chord.Length > 1e-9 ? Math.Atan2(chord.Y, chord.X) : 0.0;
    var cos = Math.Cos(-angle);
    var sin = Math.Sin(-angle);
    double minU = double.MaxValue, maxU = double.MinValue, minV = double.MaxValue, maxV = double.MinValue;
    foreach (var point in points)
    {
      var u = point.X * cos - point.Y * sin;
      var v = point.X * sin + point.Y * cos;
      minU = Math.Min(minU, u);
      maxU = Math.Max(maxU, u);
      minV = Math.Min(minV, v);
      maxV = Math.Max(maxV, v);
    }
    var centerU = (minU + maxU) / 2.0;
    var centerV = (minV + maxV) / 2.0;
    var center = new Point2d(centerU * Math.Cos(angle) - centerV * Math.Sin(angle), centerU * Math.Sin(angle) + centerV * Math.Cos(angle));
    return new ModelFrame(center, maxU - minU, maxV - minV, angle);
  }

  // Horizontal range from the stations (whole view without them); vertical range is the full view
  // (grid and bands), or only the graph when the full view does not fit maxHeight.
  private static ModelFrame ProfileFrame(ProfileView view, double? startStation, double? endStation, double? maxHeight)
  {
    var extents = view.GeometricExtents;
    double minX = extents.MinPoint.X, maxX = extents.MaxPoint.X;
    if (startStation.HasValue || endStation.HasValue)
    {
      var from = startStation ?? view.StationStart;
      var to = endStation ?? view.StationEnd;
      if (from < view.StationStart - 1e-6 || to > view.StationEnd + 1e-6 || to <= from)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"Stations {FormatStation(from)} - {FormatStation(to)} are outside profile view '{view.Name}' ({FormatStation(view.StationStart)} - {FormatStation(view.StationEnd)}).");
      }
      minX = ProfileX(view, from);
      maxX = ProfileX(view, to);
    }

    double minY = extents.MinPoint.Y, maxY = extents.MaxPoint.Y;
    if (maxHeight.HasValue && maxY - minY > maxHeight.Value)
    {
      minY = ProfileY(view, view.ElevationMin);
      maxY = ProfileY(view, view.ElevationMax);
    }
    return new ModelFrame(new Point2d((minX + maxX) / 2.0, (minY + maxY) / 2.0), Math.Abs(maxX - minX), maxY - minY, 0.0);
  }

  private static double ProfileX(ProfileView view, double station)
  {
    double x = 0, y = 0;
    if (!view.FindXYAtStationAndElevation(station, view.ElevationMin, ref x, ref y))
      throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"Profile view '{view.Name}' could not place station {FormatStation(station)}.");
    return x;
  }

  private static double ProfileY(ProfileView view, double elevation)
  {
    double x = 0, y = 0;
    if (!view.FindXYAtStationAndElevation(view.StationStart, elevation, ref x, ref y))
      throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"Profile view '{view.Name}' could not place elevation {elevation:0.##}.");
    return y;
  }

  // ---------------------------------------------------------------------------------------------
  // createPlanProfileSheets
  // ---------------------------------------------------------------------------------------------

  public static Task<object?> CreatePlanProfileSheetsAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileViewName = PluginRuntime.GetOptionalString(parameters, "profileViewName");
    var includeProfile = PluginRuntime.GetOptionalBool(parameters, "includeProfile") ?? true;
    var denominator = PluginRuntime.GetRequiredDouble(parameters, "scale");
    if (denominator <= 0) throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "scale must be positive (e.g. 1000 for 1:1000).");
    var startStation = PluginRuntime.GetOptionalDouble(parameters, "startStation");
    var endStation = PluginRuntime.GetOptionalDouble(parameters, "endStation");
    var overlap = PluginRuntime.GetOptionalDouble(parameters, "overlap") ?? 0.0;
    if (overlap < 0) throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "overlap cannot be negative.");
    var margin = ReadMargin(parameters);
    var prefix = PluginRuntime.GetOptionalString(parameters, "layoutPrefix");
    var maxSheets = PluginRuntime.GetOptionalInt(parameters, "maxSheets") ?? 30;
    if (maxSheets < 1 || maxSheets > MaxSheetsLimit) throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"maxSheets must be between 1 and {MaxSheetsLimit}.");
    var page = LayoutCommands.ReadPageOptions(parameters);
    var paperWidth = page.PaperWidth ?? 420.0;
    var paperHeight = page.PaperHeight ?? 297.0;
    var planRect = ReadRect(PluginRuntime.GetParameter(parameters, "planViewport") as JsonObject, "planViewport") ?? DefaultPlanRect(paperWidth, paperHeight, includeProfile);
    var profileRect = includeProfile
      ? ReadRect(PluginRuntime.GetParameter(parameters, "profileViewport") as JsonObject, "profileViewport") ?? DefaultProfileRect(paperWidth, paperHeight)
      : null;
    var planFrozen = LayoutCommands.ReadNames(parameters, "planFrozenLayers");
    var profileFrozen = LayoutCommands.ReadNames(parameters, "profileFrozenLayers");
    var annotationScaleName = PluginRuntime.GetOptionalString(parameters, "annotationScale");
    var frameLayer = PluginRuntime.GetOptionalString(parameters, "frameLayer");
    var titleNode = PluginRuntime.GetParameter(parameters, "titleBlock") as JsonObject;
    var titleBlock = titleNode == null ? null : ReadTitleBlockSpec(titleNode);

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      // Everything is validated before the first layout is created.
      var alignment = FindAlignment(civilDoc, transaction, alignmentName);
      var (from, to) = StationRange(alignment, startStation, endStation);
      var view = includeProfile ? FindProfileView(civilDoc, transaction, alignment, profileViewName) : null;
      var mmPerUnit = LayoutCommands.MillimetersPerDrawingUnit(database);
      _ = LayoutCommands.FindAnnotationScale(database, denominator, annotationScaleName);
      var stretch = planRect.Width * denominator / mmPerUnit * (1.0 - 2.0 * margin);
      if (overlap >= stretch)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", FormattableString.Invariant($"overlap ({overlap:0.##}) must be shorter than the stretch per sheet ({stretch:0.##} at 1:{denominator:0})."));
      var count = Math.Max(1, (int)Math.Ceiling((to - from - overlap) / (stretch - overlap) - 1e-9));
      if (count > maxSheets)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          FormattableString.Invariant($"{FormatStation(from)} - {FormatStation(to)} at 1:{denominator:0} needs {count} sheets ({stretch:0.#} per sheet) and maxSheets is {maxSheets}. Use a larger scale denominator, a wider planViewport, a shorter station range or raise maxSheets. Nothing was created."));
      }

      var baseName = string.IsNullOrWhiteSpace(prefix) ? $"{alignment.Name} PP" : prefix!;
      var names = Enumerable.Range(1, count).Select(index => count == 1 && !string.IsNullOrWhiteSpace(prefix) ? baseName : $"{baseName} {index:00}").ToList();
      foreach (var name in names) LayoutCommands.ValidateLayoutName(name);
      var existing = names.Where(name => LayoutManager.Current.LayoutExists(name)).ToList();
      if (existing.Count > 0)
        throw new JsonRpcDispatchException("CIVIL3D.CONFLICT", $"Layouts already exist: {string.Join(", ", existing)}. Delete them or pass another layoutPrefix. Nothing was created.");

      ObjectId titleBlockId = ObjectId.Null;
      var imported = false;
      if (titleBlock != null)
      {
        (titleBlockId, imported) = EnsureBlockDefinition(database, transaction, titleBlock.BlockName, titleBlock.SourcePath);
        CheckTags(titleBlock.Attributes.Keys, AvailableTags(transaction, titleBlockId, Array.Empty<Layout>()), titleBlock.BlockName);
      }

      var frameLayerId = string.IsNullOrWhiteSpace(frameLayer) ? ObjectId.Null : LookupUtils.GetLayerId(database, transaction, frameLayer);
      var modelSpace = CivilObjectUtils.GetRequiredObject<BlockTableRecord>(transaction, CivilObjectUtils.GetModelSpaceBlockId(database, transaction), OpenMode.ForWrite);
      var sheets = new List<Dictionary<string, object?>>();
      var warnings = new List<string>();
      var scaleText = FormattableString.Invariant($"1:{denominator:0.###}");

      for (var index = 0; index < count; index++)
      {
        var a = from + index * (stretch - overlap);
        var b = Math.Min(a + stretch, to);
        var sheet = LayoutCommands.CreateSheetLayout(database, transaction, names[index], page);
        var planFrame = AlignmentFrame(alignment, a, b, true);
        var planRequired = RequiredDenominator(planFrame, planRect, mmPerUnit, 0.0);
        var plan = LayoutCommands.AddViewport(database, transaction, sheet.Layout, new LayoutCommands.ViewportPlacement(
          planRect.X, planRect.Y, planRect.Width, planRect.Height, planFrame.Center, denominator, -planFrame.TwistRadians, planFrozen, true, annotationScaleName));
        plan["fits"] = denominator >= planRequired - 1e-6;
        if (!(bool)plan["fits"]!) warnings.Add($"{names[index]}: the plan stretch bends out of the viewport at {scaleText} (needs 1:{planRequired:0}).");

        Dictionary<string, object?>? profile = null;
        if (view != null && profileRect != null && (Math.Min(b, view.StationEnd) <= Math.Max(a, view.StationStart)))
        {
          warnings.Add($"{names[index]}: profile view '{view.Name}' ({FormatStation(view.StationStart)} - {FormatStation(view.StationEnd)}) does not cover this stretch; no profile viewport.");
        }
        else if (view != null && profileRect != null)
        {
          var viewHeight = profileRect.Height * denominator / mmPerUnit;
          var profileFrame = ProfileFrame(view, Math.Max(a, view.StationStart), Math.Min(b, view.StationEnd), viewHeight);
          profile = LayoutCommands.AddViewport(database, transaction, sheet.Layout, new LayoutCommands.ViewportPlacement(
            profileRect.X, profileRect.Y, profileRect.Width, profileRect.Height, profileFrame.Center, denominator, 0.0, profileFrozen, true, annotationScaleName));
          profile["fits"] = profileFrame.Height <= viewHeight + 1e-6;
          if (!(bool)profile["fits"]!) warnings.Add($"{names[index]}: profile view '{view.Name}' is taller than the profile viewport at {scaleText}; only the middle of the graph is shown.");
        }

        Dictionary<string, object?>? placed = null;
        if (titleBlock != null)
        {
          var values = titleBlock.Attributes.ToDictionary(
            pair => pair.Key,
            pair => Fill(pair.Value, alignment.Name, index + 1, count, a, b, scaleText, names[index]),
            StringComparer.OrdinalIgnoreCase);
          placed = PlaceTitleBlock(database, transaction, sheet.Layout, titleBlockId, titleBlock, values);
        }

        if (!frameLayerId.IsNull)
        {
          var halfU = planRect.Width * denominator / mmPerUnit / 2.0;
          var halfV = planRect.Height * denominator / mmPerUnit / 2.0;
          var outline = new Polyline();
          var corners = new[] { (-halfU, -halfV), (halfU, -halfV), (halfU, halfV), (-halfU, halfV) };
          var cos = Math.Cos(planFrame.TwistRadians);
          var sin = Math.Sin(planFrame.TwistRadians);
          for (var c = 0; c < corners.Length; c++)
          {
            var (u, v) = corners[c];
            outline.AddVertexAt(c, new Point2d(planFrame.Center.X + u * cos - v * sin, planFrame.Center.Y + u * sin + v * cos), 0, 0, 0);
          }
          outline.Closed = true;
          outline.LayerId = frameLayerId;
          modelSpace.AppendEntity(outline);
          transaction.AddNewlyCreatedDBObject(outline, true);
        }

        sheets.Add(new Dictionary<string, object?>
        {
          ["layoutName"] = names[index],
          ["startStation"] = Math.Round(a, 3),
          ["endStation"] = Math.Round(b, 3),
          ["planViewport"] = plan,
          ["profileViewport"] = profile,
          ["titleBlock"] = placed,
          ["template"] = sheet.Template,
        });
      }

      LayoutManager.Current.CurrentLayout = "Model";
      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["profileViewName"] = view?.Name,
        ["scale"] = scaleText,
        ["startStation"] = Math.Round(from, 3),
        ["endStation"] = Math.Round(to, 3),
        ["stretchPerSheet"] = Math.Round(stretch, 3),
        ["sheetCount"] = count,
        ["planViewportRect"] = new[] { planRect.X, planRect.Y, planRect.Width, planRect.Height },
        ["profileViewportRect"] = profileRect == null ? null : new[] { profileRect.X, profileRect.Y, profileRect.Width, profileRect.Height },
        ["titleBlockImported"] = imported,
        ["sheets"] = sheets,
        ["warnings"] = warnings,
      };
    });
  }

  private static Rect? ReadRect(JsonObject? node, string name)
  {
    if (node == null) return null;
    var rect = new Rect(
      PluginRuntime.GetRequiredDouble(node, "x"),
      PluginRuntime.GetRequiredDouble(node, "y"),
      PluginRuntime.GetRequiredDouble(node, "width"),
      PluginRuntime.GetRequiredDouble(node, "height"));
    if (rect.Width <= 0 || rect.Height <= 0) throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{name} width and height must be positive (mm of paper).");
    return rect;
  }

  // Default sheet: 15 mm side margins, a 55 mm strip at the bottom for the title block, plan on top
  // (55 %) and profile below (45 %), 5 mm apart.
  private static Rect DefaultPlanRect(double paperWidth, double paperHeight, bool withProfile)
  {
    var (left, right, bottom, top) = (15.0, paperWidth - 15.0, 55.0, paperHeight - 15.0);
    var usable = top - bottom;
    if (!withProfile) return new Rect((left + right) / 2.0, bottom + usable / 2.0, right - left, usable);
    var planHeight = (usable - 5.0) * 0.55;
    return new Rect((left + right) / 2.0, top - planHeight / 2.0, right - left, planHeight);
  }

  private static Rect DefaultProfileRect(double paperWidth, double paperHeight)
  {
    var (left, right, bottom, top) = (15.0, paperWidth - 15.0, 55.0, paperHeight - 15.0);
    var profileHeight = (top - bottom - 5.0) * 0.45;
    return new Rect((left + right) / 2.0, bottom + profileHeight / 2.0, right - left, profileHeight);
  }

  private static string Fill(string template, string alignment, int sheet, int sheets, double from, double to, string scale, string layout)
    => template
      .Replace("{alignment}", alignment, StringComparison.OrdinalIgnoreCase)
      .Replace("{sheets}", sheets.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
      .Replace("{sheet}", sheet.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
      .Replace("{startStation}", FormatStation(from), StringComparison.OrdinalIgnoreCase)
      .Replace("{endStation}", FormatStation(to), StringComparison.OrdinalIgnoreCase)
      .Replace("{scale}", scale, StringComparison.OrdinalIgnoreCase)
      .Replace("{layout}", layout, StringComparison.OrdinalIgnoreCase);

  // Civil-style station with a decimal comma (ITZA standard): 1234.5 -> "1+234,50".
  internal static string FormatStation(double station)
  {
    var sign = station < 0 ? "-" : string.Empty;
    var centimetres = (long)Math.Round(Math.Abs(station) * 100.0);
    var kilometres = centimetres / 100000;
    var metres = (centimetres % 100000) / 100.0;
    return sign + kilometres.ToString(CultureInfo.InvariantCulture) + "+" + metres.ToString("000.00", CultureInfo.InvariantCulture).Replace('.', ',');
  }

  // ---------------------------------------------------------------------------------------------
  // Lookups
  // ---------------------------------------------------------------------------------------------

  private static Layout FindLayout(Database database, Transaction transaction, string layoutName, OpenMode mode)
  {
    var id = LayoutManager.Current.GetLayoutId(layoutName);
    if (id.IsNull || string.Equals(layoutName, "Model", StringComparison.OrdinalIgnoreCase))
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.OBJECT_NOT_FOUND",
        $"Layout '{layoutName}' was not found. {ResponseShapes.FormatAvailable(LayoutCommands.LayoutNames(database, transaction))}");
    }
    return CivilObjectUtils.GetRequiredObject<Layout>(transaction, id, mode);
  }

  private static IEnumerable<Viewport> ModelViewports(Transaction transaction, Layout layout)
  {
    var ids = layout.GetViewports();
    if (ids.Count > 0)
    {
      // Index 0 is the paper-space viewport itself.
      for (var i = 1; i < ids.Count; i++) yield return CivilObjectUtils.GetRequiredObject<Viewport>(transaction, ids[i], OpenMode.ForRead);
      yield break;
    }

    // A layout never activated has no viewport list; its first viewport entity is the paper one.
    var first = true;
    var space = CivilObjectUtils.GetRequiredObject<BlockTableRecord>(transaction, layout.BlockTableRecordId, OpenMode.ForRead);
    foreach (ObjectId id in space)
    {
      if (transaction.GetObject(id, OpenMode.ForRead) is not Viewport viewport) continue;
      if (first)
      {
        first = false;
        continue;
      }
      yield return viewport;
    }
  }

  private static string BlockName(Transaction transaction, BlockReference reference)
  {
    var id = reference.IsDynamicBlock ? reference.DynamicBlockTableRecord : reference.BlockTableRecord;
    return CivilObjectUtils.GetRequiredObject<BlockTableRecord>(transaction, id, OpenMode.ForRead).Name;
  }

  private static Alignment FindAlignment(CivilDocument civilDoc, Transaction transaction, string name)
  {
    var names = new List<string>();
    foreach (ObjectId id in civilDoc.GetAlignmentIds())
    {
      var alignment = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, id, OpenMode.ForRead);
      if (string.Equals(alignment.Name, name, StringComparison.OrdinalIgnoreCase)) return alignment;
      names.Add(alignment.Name);
    }
    throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Alignment '{name}' was not found. {ResponseShapes.FormatAvailable(names)}");
  }

  // With an alignment, only its profile views; a single one is used when no name is given.
  private static ProfileView FindProfileView(CivilDocument civilDoc, Transaction transaction, Alignment? alignment, string? name)
  {
    var alignmentIds = alignment == null ? civilDoc.GetAlignmentIds().Cast<ObjectId>() : new[] { alignment.ObjectId };
    var views = new List<ProfileView>();
    foreach (var alignmentId in alignmentIds)
    {
      var owner = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, alignmentId, OpenMode.ForRead);
      foreach (ObjectId id in owner.GetProfileViewIds())
      {
        views.Add(CivilObjectUtils.GetRequiredObject<ProfileView>(transaction, id, OpenMode.ForRead));
      }
    }

    if (!string.IsNullOrWhiteSpace(name))
    {
      return views.FirstOrDefault(view => string.Equals(view.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Profile view '{name}' was not found{(alignment == null ? string.Empty : $" for alignment '{alignment.Name}'")}. {ResponseShapes.FormatAvailable(views.Select(view => view.Name))}");
    }
    if (views.Count == 1) return views[0];
    throw new JsonRpcDispatchException(
      views.Count == 0 ? "CIVIL3D.OBJECT_NOT_FOUND" : "CIVIL3D.INVALID_INPUT",
      views.Count == 0
        ? $"Alignment '{alignment?.Name}' has no profile view; create one (civil3d_profile view_create) or pass includeProfile false."
        : $"Alignment '{alignment?.Name}' has {views.Count} profile views; pass profileViewName. {ResponseShapes.FormatAvailable(views.Select(view => view.Name))}");
  }

  private static (double From, double To) StationRange(Alignment alignment, double? startStation, double? endStation)
  {
    var from = startStation ?? alignment.StartingStation;
    var to = endStation ?? alignment.EndingStation;
    AlignmentProfileHelpers.EnsureStationInRange(from, alignment.StartingStation, alignment.EndingStation, "startStation");
    AlignmentProfileHelpers.EnsureStationInRange(to, alignment.StartingStation, alignment.EndingStation, "endStation");
    if (to <= from) throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "endStation must be greater than startStation.");
    return (from, to);
  }
}
