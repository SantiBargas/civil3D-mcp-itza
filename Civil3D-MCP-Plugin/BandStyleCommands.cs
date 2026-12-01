using System.Text.Json.Nodes;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices.Styles;

namespace Civil3DMcpPlugin;

/// <summary>
/// Band styles (BandStyle and its 8 subclasses: height, title, text, display components and the label styles
/// each band uses) and band sets (ProfileViewBandSetStyle / SectionViewBandSetStyle: which bands go on top and
/// bottom, with their intervals). Every member was checked in the AeccDbMgd 2026 metadata.
/// </summary>
public static class BandStyleCommands
{
  private sealed record BandKind(string Name, BandType Type, string View);

  private static readonly BandKind[] BandKinds =
  {
    new("profile_data", BandType.ProfileData, "profile"),
    new("vertical_geometry", BandType.VerticalGeometry, "profile"),
    new("horizontal_geometry", BandType.HorizontalGeometry, "profile"),
    new("superelevation", BandType.SuperelevationData, "profile"),
    new("sectional_data", BandType.SectionalData, "profile"),
    new("pipe_network", BandType.PipeNetwork, "profile"),
    new("section_data", BandType.SectionData, "section"),
    new("section_segment", BandType.SectionSegment, "section"),
  };

  private const int MaxBandsPerLocation = 20;

  // ─── band styles ──────────────────────────────────────────────────────────

  public static Task<object?> GetBandStyleAsync(JsonObject? parameters)
  {
    var kind = ResolveKind(PluginRuntime.GetRequiredString(parameters, "bandType"));
    var styleName = PluginRuntime.GetRequiredString(parameters, "styleName");

    return CivilExecution.ReadAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (CivilDocument)civilDocObject;
      var style = FindBandStyle(civilDoc, transaction, kind, styleName, OpenMode.ForRead);
      var result = DescribeBandStyle(style, kind, transaction, true);
      result["display"] = StyleEditCommands.DescribeDisplay(style);
      return result;
    });
  }

  public static Task<object?> CreateBandStyleAsync(JsonObject? parameters)
  {
    var kind = ResolveKind(PluginRuntime.GetRequiredString(parameters, "bandType"));
    var baseStyle = PluginRuntime.GetRequiredString(parameters, "baseStyle");
    var newName = PluginRuntime.GetRequiredString(parameters, "newName");
    var edits = BandEdits.Read(parameters);

    return CivilExecution.WriteAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (CivilDocument)civilDocObject;
      var styles = StyleEditCommands.OpenAll(StyleEditCommands.ObjectStyleIds(civilDoc, ObjectTypeOf(kind)), transaction);
      if (styles.Any(style => string.Equals(style.Name, newName, StringComparison.OrdinalIgnoreCase)))
        throw new JsonRpcDispatchException("CIVIL3D.CONFLICT", $"{kind.Name} band style '{newName}' already exists. Nothing was created.");
      var source = (BandStyle)(styles.FirstOrDefault(style => string.Equals(style.Name, baseStyle, StringComparison.OrdinalIgnoreCase))
        ?? throw ResponseShapes.NotFound($"{kind.Name} band style", baseStyle, styles.Select(style => style.Name)));

      var created = CivilObjectUtils.GetRequiredObject<BandStyle>(transaction, source.CopyAsSibling(newName), OpenMode.ForWrite);
      CivilObjectUtils.StampNewStyle(created);
      var sourceSlots = LabelSlots(source).ToDictionary(slot => slot.Slot, slot => slot.Id);
      // If the copy still points at the base style's label styles, editing them would also change the base.
      var shared = LabelSlots(created).Where(slot => !slot.Id.IsNull && sourceSlots.TryGetValue(slot.Slot, out var id) && id == slot.Id).Select(slot => slot.Slot).ToList();
      var editedSlots = edits.SlotsTouched(LabelSlots(created).Select(slot => slot.Slot));
      var conflict = shared.Intersect(editedSlots).ToList();
      if (conflict.Count > 0)
        throw new JsonRpcDispatchException(
          "CIVIL3D.CONFLICT",
          $"The copy shares the label styles of '{source.Name}' for {string.Join(", ", conflict)}; editing them would also change the base style. Create it without 'labels'/'decimalSeparator' and edit the labels with label_style_edit. Nothing was created.");

      var changes = edits.Apply(created, database, transaction, "created");
      var result = new Dictionary<string, object?>
      {
        ["bandType"] = kind.Name,
        ["name"] = created.Name,
        ["baseStyle"] = source.Name,
        ["handle"] = CivilObjectUtils.GetHandle(created),
        ["sharedLabelStylesWithBase"] = shared,
        ["changes"] = changes,
      };
      if (edits.Detail) result["style"] = DescribeBandStyle(created, kind, transaction, true);
      return result;
    });
  }

  public static Task<object?> EditBandStyleAsync(JsonObject? parameters)
  {
    var kind = ResolveKind(PluginRuntime.GetRequiredString(parameters, "bandType"));
    var styleName = PluginRuntime.GetRequiredString(parameters, "styleName");
    var edits = BandEdits.Read(parameters);
    if (edits.IsEmpty)
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        "Provide at least one of bandHeight, title, textHeight, textStyle, titleLocation, titleBoxPosition, titleBoxWidth, offsetFromBand, description, display, labels or decimalSeparator.");

    return CivilExecution.WriteAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (CivilDocument)civilDocObject;
      var style = FindBandStyle(civilDoc, transaction, kind, styleName, OpenMode.ForWrite);
      var changes = edits.Apply(style, database, transaction, "changed");
      var result = new Dictionary<string, object?>
      {
        ["bandType"] = kind.Name,
        ["name"] = style.Name,
        ["isUsed"] = style.IsUsed,
        ["changes"] = changes,
      };
      if (edits.Detail) result["style"] = DescribeBandStyle(style, kind, transaction, true);
      return result;
    });
  }

  private sealed class BandEdits
  {
    public double? BandHeight { get; private init; }
    public string? Title { get; private init; }
    public double? TextHeight { get; private init; }
    public string? TextStyle { get; private init; }
    public BandTitleTextLocation? TitleLocation { get; private init; }
    public BandTitleBoxPosition? TitleBoxPosition { get; private init; }
    public double? TitleBoxWidth { get; private init; }
    public double? OffsetFromBand { get; private init; }
    public string? Description { get; private init; }
    public bool CreateLayers { get; private init; }
    public bool Detail { get; private init; }
    public List<JsonObject> Display { get; private init; } = new();
    public List<JsonObject> Labels { get; private init; } = new();
    public string? DecimalSeparator { get; private init; }

    public bool IsEmpty => BandHeight == null && Title == null && TextHeight == null && TextStyle == null && TitleLocation == null &&
      TitleBoxPosition == null && TitleBoxWidth == null && OffsetFromBand == null && Description == null &&
      Display.Count == 0 && Labels.Count == 0 && DecimalSeparator == null;

    public static BandEdits Read(JsonObject? parameters)
    {
      var decimalSeparator = PluginRuntime.GetOptionalString(parameters, "decimalSeparator");
      if (decimalSeparator != null) LabelStyleExtras.Read(null, null, decimalSeparator);
      return new BandEdits
      {
        BandHeight = Positive(PluginRuntime.GetOptionalDouble(parameters, "bandHeight"), "bandHeight"),
        Title = PluginRuntime.GetOptionalString(parameters, "title"),
        TextHeight = Positive(PluginRuntime.GetOptionalDouble(parameters, "textHeight"), "textHeight"),
        TextStyle = PluginRuntime.GetOptionalString(parameters, "textStyle"),
        TitleLocation = PluginRuntime.GetOptionalString(parameters, "titleLocation")?.ToLowerInvariant() switch
        {
          null => null,
          "left" => BandTitleTextLocation.Left,
          "center" => BandTitleTextLocation.Center,
          "right" => BandTitleTextLocation.Right,
          var other => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"titleLocation '{other}' is not valid. Valid: left, center, right."),
        },
        TitleBoxPosition = PluginRuntime.GetOptionalString(parameters, "titleBoxPosition")?.ToLowerInvariant() switch
        {
          null => null,
          "left" => BandTitleBoxPosition.LeftOfBand,
          "right" => BandTitleBoxPosition.RightOfBand,
          var other => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"titleBoxPosition '{other}' is not valid. Valid: left, right."),
        },
        TitleBoxWidth = Positive(PluginRuntime.GetOptionalDouble(parameters, "titleBoxWidth"), "titleBoxWidth"),
        OffsetFromBand = PluginRuntime.GetOptionalDouble(parameters, "offsetFromBand"),
        Description = PluginRuntime.GetOptionalString(parameters, "description"),
        CreateLayers = PluginRuntime.GetOptionalBool(parameters, "createLayers") ?? false,
        Detail = PluginRuntime.GetOptionalBool(parameters, "detail") ?? false,
        Display = StyleEditCommands.DisplayEdits(parameters),
        Labels = (PluginRuntime.GetParameter(parameters, "labels") as JsonArray)?.OfType<JsonObject>().ToList() ?? new List<JsonObject>(),
        DecimalSeparator = decimalSeparator,
      };
    }

    public IEnumerable<string> SlotsTouched(IEnumerable<string> allSlots)
    {
      if (DecimalSeparator != null) return allSlots;
      return Labels.Select(label => PluginRuntime.GetOptionalString(label, "slot")?.ToLowerInvariant()).Where(slot => slot != null).Select(slot => slot!);
    }

    // Validates names (text style, slots, components) before the first write; any throw aborts the transaction.
    public Dictionary<string, object?> Apply(BandStyle style, Database database, Transaction transaction, string verb)
    {
      if (TextStyle != null) StyleEditCommands.EnsureTextStyle(database, transaction, TextStyle, "textStyle");
      var slots = LabelSlots(style);
      var labelEdits = new List<(string Slot, ObjectId Id, JsonObject Spec)>();
      for (var index = 0; index < Labels.Count; index++)
      {
        var spec = Labels[index];
        var slotName = PluginRuntime.GetRequiredString(spec, "slot");
        var slot = slots.FirstOrDefault(candidate => string.Equals(candidate.Slot, slotName, StringComparison.OrdinalIgnoreCase));
        if (slot.Slot == null)
          throw new JsonRpcDispatchException(
            "CIVIL3D.OBJECT_NOT_FOUND",
            $"labels[{index}]: '{slotName}' is not a label slot of a {style.BandType} band. Slots: {string.Join(", ", slots.Select(candidate => candidate.Slot))}. Nothing was {verb}.");
        if (slot.Id.IsNull)
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"labels[{index}]: '{style.Name}' has no label style in slot '{slot.Slot}'. Nothing was {verb}.");
        labelEdits.Add((slot.Slot, slot.Id, spec));
      }

      var changes = new Dictionary<string, object?>();
      try
      {
        if (BandHeight.HasValue) { style.BandHeight = BandHeight.Value; changes["bandHeight"] = style.BandHeight; }
        if (Title != null)
        {
          style.Text = Title;
          changes["title"] = style.Text;
          // Live 11-25: the drawn title comes from the title label style's text component, not from BandStyle.Text.
          if (!style.TitleTextLabelStyleId.IsNull
            && transaction.GetObject(style.TitleTextLabelStyleId, OpenMode.ForWrite) is LabelStyle titleStyle)
          {
            foreach (ObjectId id in titleStyle.GetComponents(LabelStyleComponentType.Text))
            {
              if (transaction.GetObject(id, OpenMode.ForWrite) is LabelStyleTextComponent titleText)
              {
                titleText.Text.Contents.Value = Title;
                changes["titleLabelUpdated"] = true;
                break;
              }
            }
          }
        }
        if (TextHeight.HasValue) { style.TextHeight = TextHeight.Value; changes["textHeight"] = style.TextHeight; }
        if (TextStyle != null) { style.TextStyle = TextStyle; changes["textStyle"] = style.TextStyle; }
        if (TitleLocation.HasValue) { style.TextLocation = TitleLocation.Value; changes["titleLocation"] = style.TextLocation.ToString(); }
        if (TitleBoxPosition.HasValue) { style.TextBoxPosition = TitleBoxPosition.Value; changes["titleBoxPosition"] = style.TextBoxPosition.ToString(); }
        if (TitleBoxWidth.HasValue) { style.TextBoxWidth = TitleBoxWidth.Value; changes["titleBoxWidth"] = style.TextBoxWidth; }
        if (OffsetFromBand.HasValue) { style.OffsetFromBand = OffsetFromBand.Value; changes["offsetFromBand"] = style.OffsetFromBand; }
        if (Description != null) { style.Description = Description; changes["description"] = Description; }
      }
      catch (Exception exception) when (exception is not JsonRpcDispatchException)
      {
        throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"Band style '{style.Name}': {exception.Message} Nothing was {verb}.");
      }

      if (Display.Count > 0)
        changes["display"] = StyleEditCommands.ApplyDisplayEdits(style, Display, database, transaction, CreateLayers, verb);

      var labelChanges = new List<Dictionary<string, object?>>();
      foreach (var (slot, id, spec) in labelEdits)
      {
        var labelStyle = CivilObjectUtils.GetRequiredObject<LabelStyle>(transaction, id, OpenMode.ForWrite);
        var components = (PluginRuntime.GetParameter(spec, "components") as JsonArray)?.OfType<JsonObject>().ToList() ?? new List<JsonObject>();
        LabelStyleCommands.ApplyComponentEdits(labelStyle, components, transaction, $"{style.Name} / {slot}", verb);
        var separator = PluginRuntime.GetOptionalString(spec, "decimalSeparator");
        labelChanges.Add(new Dictionary<string, object?>
        {
          ["slot"] = slot,
          ["labelStyle"] = labelStyle.Name,
          ["componentsEdited"] = components.Count,
          ["decimalFieldsChanged"] = separator == null ? null : LabelStyleExtras.SetDecimalSeparator(labelStyle, transaction, separator),
        });
      }
      if (DecimalSeparator != null)
      {
        foreach (var (slot, id) in slots.Where(candidate => !candidate.Id.IsNull))
        {
          var labelStyle = CivilObjectUtils.GetRequiredObject<LabelStyle>(transaction, id, OpenMode.ForWrite);
          labelChanges.Add(new Dictionary<string, object?>
          {
            ["slot"] = slot,
            ["labelStyle"] = labelStyle.Name,
            ["decimalFieldsChanged"] = LabelStyleExtras.SetDecimalSeparator(labelStyle, transaction, DecimalSeparator),
          });
        }
      }
      if (labelChanges.Count > 0) changes["labels"] = labelChanges;
      return changes;
    }

    private static double? Positive(double? value, string name) =>
      value is <= 0 ? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{name} must be positive.") : value;
  }

  private static Dictionary<string, object?> DescribeBandStyle(BandStyle style, BandKind kind, Transaction transaction, bool withComponents)
  {
    var labels = new List<Dictionary<string, object?>>();
    foreach (var (slot, id) in LabelSlots(style))
    {
      var entry = new Dictionary<string, object?> { ["slot"] = slot };
      if (!id.IsNull && transaction.GetObject(id, OpenMode.ForRead) is LabelStyle labelStyle)
      {
        entry["labelStyle"] = labelStyle.Name;
        entry["handle"] = CivilObjectUtils.GetHandle(labelStyle);
        if (withComponents) entry["components"] = LabelStyleCommands.DescribeComponents(labelStyle, transaction);
      }
      labels.Add(entry);
    }

    return new Dictionary<string, object?>
    {
      ["bandType"] = kind.Name,
      ["name"] = style.Name,
      ["handle"] = CivilObjectUtils.GetHandle(style),
      ["description"] = style.Description,
      ["isUsed"] = style.IsUsed,
      ["bandHeight"] = style.BandHeight,
      ["title"] = style.Text,
      ["textHeight"] = style.TextHeight,
      ["textStyle"] = style.TextStyle,
      ["titleLocation"] = style.TextLocation.ToString(),
      ["titleBoxPosition"] = style.TextBoxPosition.ToString(),
      ["titleBoxWidth"] = style.TextBoxWidth,
      ["offsetFromBand"] = style.OffsetFromBand,
      ["labels"] = labels,
    };
  }

  // Typed per band class: each one exposes its own label style ids (get-only; the label styles are edited in place).
  private static List<(string Slot, ObjectId Id)> LabelSlots(BandStyle style)
  {
    var slots = new List<(string Slot, ObjectId Id)> { ("title", style.TitleTextLabelStyleId) };
    switch (style)
    {
      case ProfileDataBandStyle b:
        slots.AddRange(new[]
        {
          ("major_station", b.MajorIncrementLabelStyleId), ("minor_station", b.MinorIncrementLabelStyleId),
          ("horizontal_geometry_point", b.HGPLabelStyleId), ("vertical_geometry_point", b.VGPLabelStyleId),
          ("station_equation", b.StationEquationLabelStyleId), ("incremental_distance", b.IncrementalDistanceLabelStyleId),
        });
        break;
      case VerticalGeometryBandStyle b:
        slots.AddRange(new[]
        {
          ("uphill_tangent", b.UphillTangentLabelStyleId), ("downhill_tangent", b.DownhillTangentLabelStyleId),
          ("crest_curve", b.CrestCurveLabelStyleId), ("sag_curve", b.SagCurveLabelStyleId),
        });
        break;
      case HorizontalGeometryBandStyle b:
        slots.AddRange(new[]
        {
          ("tangent", b.TangentLabelStyleId), ("curve", b.CurveLabelStyleId),
          ("spiral", b.SpiralLabelStyleId), ("point_of_intersection", b.PointOfIntersectionLabelStyleId),
        });
        break;
      case SuperelevationDataBandStyle b:
        slots.AddRange(new[]
        {
          ("normal_crown", b.NormalCrownLabelStyleId), ("level_crown", b.LevelCrownLabelStyleId),
          ("reverse_crown", b.ReverseCrownLabelStyleId), ("full_super", b.FullSuperLabelStyleId),
          ("shoulder_critical_points", b.ShoulderCriticalPointsLabelStyleId), ("slope_transition_region", b.SlopeTransitionRegionLabelStyleId),
        });
        break;
      case SectionalDataBandStyle b:
        slots.AddRange(new[]
        {
          ("sample_line_station", b.SampleLineStationLabelStyleId), ("incremental_section_data", b.IncrementalSectionDataLabelStyleId),
        });
        break;
      case PipeNetworkBandStyle b:
        slots.AddRange(new[] { ("pipe", b.PipeLabelStyleId), ("structure", b.StructureLabelStyleId) });
        break;
      case SectionDataBandStyle b:
        slots.AddRange(new[]
        {
          ("major_offset", b.MajorIncrementLabelStyleId), ("minor_offset", b.MinorIncrementLabelStyleId),
          ("centerline", b.CenterlineLabelStyleId), ("sample_line_vertices", b.SampleLineVerticesLabelStyleId),
          ("grade_breaks", b.GradeBreaksLabelStyleId), ("incremental_distance", b.IncrementalDistanceLabelStyleId),
        });
        break;
      case SectionSegmentBandStyle b:
        slots.Add(("segments", b.SegmentsLabelStyleId));
        break;
    }
    return slots;
  }

  private static BandKind ResolveKind(string name) =>
    BandKinds.FirstOrDefault(kind => string.Equals(kind.Name, name, StringComparison.OrdinalIgnoreCase))
    ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Unknown bandType '{name}'. Valid: {string.Join(", ", BandKinds.Select(kind => kind.Name))}.");

  private static string ObjectTypeOf(BandKind kind) => $"band_{kind.Name}";

  private static BandStyle FindBandStyle(CivilDocument civilDoc, Transaction transaction, BandKind kind, string name, OpenMode mode)
  {
    var styles = StyleEditCommands.OpenAll(StyleEditCommands.ObjectStyleIds(civilDoc, ObjectTypeOf(kind)), transaction);
    var match = styles.FirstOrDefault(style => string.Equals(style.Name, name, StringComparison.OrdinalIgnoreCase))
      ?? throw ResponseShapes.NotFound($"{kind.Name} band style", name, styles.Select(style => style.Name));
    return CivilObjectUtils.GetRequiredObject<BandStyle>(transaction, match.ObjectId, mode);
  }

  // ─── band sets ────────────────────────────────────────────────────────────

  public static Task<object?> GetBandSetAsync(JsonObject? parameters)
  {
    var view = ViewOf(PluginRuntime.GetRequiredString(parameters, "viewType"));
    var name = PluginRuntime.GetRequiredString(parameters, "name");

    return CivilExecution.ReadAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (CivilDocument)civilDocObject;
      var set = FindBandSet(civilDoc, transaction, view, name, OpenMode.ForRead);
      return DescribeBandSet(set, view, transaction);
    });
  }

  public static Task<object?> CreateBandSetAsync(JsonObject? parameters)
  {
    var view = ViewOf(PluginRuntime.GetRequiredString(parameters, "viewType"));
    var newName = PluginRuntime.GetRequiredString(parameters, "newName");
    var baseSet = PluginRuntime.GetOptionalString(parameters, "baseSet");
    var edits = BandSetEdits.FromParameters(parameters);

    return CivilExecution.WriteAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (CivilDocument)civilDocObject;
      var sets = StyleEditCommands.OpenAll(BandSetIds(civilDoc, view), transaction);
      if (sets.Any(set => string.Equals(set.Name, newName, StringComparison.OrdinalIgnoreCase)))
        throw new JsonRpcDispatchException("CIVIL3D.CONFLICT", $"{view} view band set '{newName}' already exists. Nothing was created.");

      ObjectId newId;
      if (baseSet != null)
      {
        var source = sets.FirstOrDefault(set => string.Equals(set.Name, baseSet, StringComparison.OrdinalIgnoreCase))
          ?? throw ResponseShapes.NotFound($"{view} view band set", baseSet, sets.Select(set => set.Name));
        newId = source.CopyAsSibling(newName);
      }
      else
      {
        newId = view == "profile" ? civilDoc.Styles.ProfileViewBandSetStyles.Add(newName) : civilDoc.Styles.SectionViewBandSetStyles.Add(newName);
      }
      var created = CivilObjectUtils.GetRequiredObject<BandSetStyle>(transaction, newId, OpenMode.ForWrite);
      edits.Apply(created, view, civilDoc, database, transaction, "created");
      var result = DescribeBandSet(created, view, transaction);
      result["baseSet"] = baseSet;
      return result;
    });
  }

  public static Task<object?> EditBandSetAsync(JsonObject? parameters)
  {
    var view = ViewOf(PluginRuntime.GetRequiredString(parameters, "viewType"));
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var edits = BandSetEdits.FromParameters(parameters);
    if (edits.IsEmpty)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Provide top, bottom, itemEdits, matchIncrementToGridIntervals or description.");

    return CivilExecution.WriteAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (CivilDocument)civilDocObject;
      var set = FindBandSet(civilDoc, transaction, view, name, OpenMode.ForWrite);
      edits.Apply(set, view, civilDoc, database, transaction, "changed");
      var result = DescribeBandSet(set, view, transaction);
      result["isUsed"] = set.IsUsed;
      return result;
    });
  }

  private sealed class BandSetEdits
  {
    public List<JsonObject>? Top { get; private init; }
    public List<JsonObject>? Bottom { get; private init; }
    public List<JsonObject> ItemEdits { get; private init; } = new();
    public bool? MatchIncrement { get; private init; }
    public string? Description { get; private init; }

    public bool IsEmpty => Top == null && Bottom == null && ItemEdits.Count == 0 && MatchIncrement == null && Description == null;

    public static BandSetEdits FromParameters(JsonObject? parameters) => new()
    {
      Top = (PluginRuntime.GetParameter(parameters, "top") as JsonArray)?.OfType<JsonObject>().ToList(),
      Bottom = (PluginRuntime.GetParameter(parameters, "bottom") as JsonArray)?.OfType<JsonObject>().ToList(),
      ItemEdits = (PluginRuntime.GetParameter(parameters, "itemEdits") as JsonArray)?.OfType<JsonObject>().ToList() ?? new List<JsonObject>(),
      MatchIncrement = PluginRuntime.GetOptionalBool(parameters, "matchIncrementToGridIntervals"),
      Description = PluginRuntime.GetOptionalString(parameters, "description"),
    };

    public void Apply(BandSetStyle set, string view, CivilDocument civilDoc, Database database, Transaction transaction, string verb)
    {
      foreach (var (location, specs) in new[] { (BandLocationType.Top, Top), (BandLocationType.Bottom, Bottom) })
      {
        if (specs == null) continue;
        if (specs.Count > MaxBandsPerLocation)
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"At most {MaxBandsPerLocation} bands per location.");
        var resolved = specs.Select((spec, index) => ResolveBandSpec(spec, $"{location.ToString().ToLowerInvariant()}[{index}]", view, civilDoc, transaction, verb)).ToList();
        Guard(set.Name, verb, () =>
        {
          if (set is ProfileViewBandSetStyle profileSet)
          {
            using var items = new ProfileViewBandSetItemCollection(location, profileSet.ObjectId);
            items.RemoveAll();
            foreach (var (_, styleId, spec) in resolved)
            {
              items.Add(styleId);
              ApplyItem(items[items.Count - 1], spec);
            }
            if (location == BandLocationType.Top) profileSet.SetTopBandSetItems(items); else profileSet.SetBottomBandSetItems(items);
          }
          else if (set is SectionViewBandSetStyle sectionSet)
          {
            using var items = new SectionViewBandSetItemCollection(location, sectionSet.ObjectId);
            items.RemoveAll();
            foreach (var (_, styleId, spec) in resolved)
            {
              items.Add(styleId);
              ApplyItem(items[items.Count - 1], spec);
            }
            if (location == BandLocationType.Top) sectionSet.SetTopBandSetItems(items); else sectionSet.SetBottomBandSetItems(items);
          }
        });
      }

      for (var index = 0; index < ItemEdits.Count; index++)
      {
        var edit = ItemEdits[index];
        var where = $"itemEdits[{index}]";
        var location = (PluginRuntime.GetOptionalString(edit, "location") ?? "bottom").ToLowerInvariant() switch
        {
          "top" => BandLocationType.Top,
          "bottom" => BandLocationType.Bottom,
          var other => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: location '{other}' is not valid. Valid: top, bottom."),
        };
        var itemIndex = PluginRuntime.GetOptionalInt(edit, "index")
          ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: 'index' is required.");
        string? newStyle = PluginRuntime.GetOptionalString(edit, "bandStyle");
        Guard(set.Name, verb, () =>
        {
          if (set is ProfileViewBandSetStyle profileSet)
          {
            using var items = location == BandLocationType.Top ? profileSet.GetTopBandSetItems() : profileSet.GetBottomBandSetItems();
            CheckIndex(itemIndex, items.Count, where, verb);
            var item = items[itemIndex];
            if (newStyle != null) item.BandStyleId = BandStyleIdFor(item.BandType, newStyle, civilDoc, transaction, where, verb);
            ApplyItem(item, edit);
            if (location == BandLocationType.Top) profileSet.SetTopBandSetItems(items); else profileSet.SetBottomBandSetItems(items);
          }
          else if (set is SectionViewBandSetStyle sectionSet)
          {
            using var items = location == BandLocationType.Top ? sectionSet.GetTopBandSetItems() : sectionSet.GetBottomBandSetItems();
            CheckIndex(itemIndex, items.Count, where, verb);
            var item = items[itemIndex];
            if (newStyle != null) item.BandStyleId = BandStyleIdFor(item.BandType, newStyle, civilDoc, transaction, where, verb);
            ApplyItem(item, edit);
            if (location == BandLocationType.Top) sectionSet.SetTopBandSetItems(items); else sectionSet.SetBottomBandSetItems(items);
          }
        });
      }

      if (MatchIncrement.HasValue) set.MatchIncrementToGridIntervals = MatchIncrement.Value;
      if (Description != null) set.Description = Description;
    }
  }

  private static (BandKind Kind, ObjectId StyleId, JsonObject Spec) ResolveBandSpec(
    JsonObject spec, string where, string view, CivilDocument civilDoc, Transaction transaction, string verb)
  {
    var kind = ResolveKind(PluginRuntime.GetRequiredString(spec, "bandType"));
    if (kind.View != view)
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"{where}: a {kind.Name} band does not go in a {view} view band set. Valid: {string.Join(", ", BandKinds.Where(candidate => candidate.View == view).Select(candidate => candidate.Name))}. Nothing was {verb}.");
    var styleName = PluginRuntime.GetRequiredString(spec, "bandStyle");
    var styles = StyleEditCommands.OpenAll(StyleEditCommands.ObjectStyleIds(civilDoc, ObjectTypeOf(kind)), transaction);
    var match = styles.FirstOrDefault(style => string.Equals(style.Name, styleName, StringComparison.OrdinalIgnoreCase))
      ?? throw new JsonRpcDispatchException(
        "CIVIL3D.OBJECT_NOT_FOUND",
        $"{where}: {kind.Name} band style '{styleName}' was not found. {ResponseShapes.FormatAvailable(styles.Select(style => style.Name))} Nothing was {verb}.");
    return (kind, match.ObjectId, spec);
  }

  private static ObjectId BandStyleIdFor(BandType type, string styleName, CivilDocument civilDoc, Transaction transaction, string where, string verb)
  {
    var kind = BandKinds.First(candidate => candidate.Type == type);
    var styles = StyleEditCommands.OpenAll(StyleEditCommands.ObjectStyleIds(civilDoc, ObjectTypeOf(kind)), transaction);
    return (styles.FirstOrDefault(style => string.Equals(style.Name, styleName, StringComparison.OrdinalIgnoreCase))
      ?? throw new JsonRpcDispatchException(
        "CIVIL3D.OBJECT_NOT_FOUND",
        $"{where}: {kind.Name} band style '{styleName}' was not found. {ResponseShapes.FormatAvailable(styles.Select(style => style.Name))} Nothing was {verb}.")).ObjectId;
  }

  private static void ApplyItem(BandSetItem item, JsonObject spec)
  {
    var gap = PluginRuntime.GetOptionalDouble(spec, "gap");
    if (gap.HasValue) item.Gap = gap.Value;
    var major = PluginRuntime.GetOptionalDouble(spec, "majorInterval");
    var minor = PluginRuntime.GetOptionalDouble(spec, "minorInterval");
    if (major is <= 0 || minor is <= 0)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "majorInterval and minorInterval must be positive.");
    var showLabels = PluginRuntime.GetOptionalBool(spec, "showLabels");
    if (showLabels.HasValue) item.ShowLabels = showLabels.Value;
    var weeding = PluginRuntime.GetOptionalDouble(spec, "weeding");
    if (weeding.HasValue) item.Weeding = weeding.Value;
    var stagger = PluginRuntime.GetOptionalString(spec, "staggerLabels");
    if (stagger != null) item.StaggerLabel = ParseStagger(stagger);
    var staggerHeight = PluginRuntime.GetOptionalDouble(spec, "staggerLineHeight");
    if (staggerHeight.HasValue) item.StaggerLineHeight = staggerHeight.Value;
    var atStart = PluginRuntime.GetOptionalBool(spec, "labelAtStart");
    var atEnd = PluginRuntime.GetOptionalBool(spec, "labelAtEnd");
    // The derived items redeclare the intervals, so they are set through the derived type.
    switch (item)
    {
      case ProfileViewBandSetItem profileItem:
        if (major.HasValue) profileItem.MajorInterval = major.Value;
        if (minor.HasValue) profileItem.MinorInterval = minor.Value;
        if (atStart.HasValue) profileItem.LabelAtStartStation = atStart.Value;
        if (atEnd.HasValue) profileItem.LabelAtEndStation = atEnd.Value;
        break;
      case SectionViewBandSetItem sectionItem:
        if (major.HasValue) sectionItem.MajorInterval = major.Value;
        if (minor.HasValue) sectionItem.MinorInterval = minor.Value;
        if (atStart.HasValue) sectionItem.LabelAtStartOffset = atStart.Value;
        if (atEnd.HasValue) sectionItem.LabelAtEndOffset = atEnd.Value;
        break;
    }
  }

  private static List<BandSetItem> ItemsOf(ProfileViewBandSetItemCollection items)
  {
    var result = new List<BandSetItem>();
    foreach (var item in items) result.Add(item);
    return result;
  }

  private static List<BandSetItem> ItemsOf(SectionViewBandSetItemCollection items)
  {
    var result = new List<BandSetItem>();
    foreach (var item in items) result.Add(item);
    return result;
  }

  internal static StaggerLabelType ParseStagger(string value) => value.ToLowerInvariant() switch
  {
    "none" => StaggerLabelType.None,
    "left" => StaggerLabelType.Left,
    "right" => StaggerLabelType.Right,
    "both" => StaggerLabelType.Both,
    _ => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"staggerLabels '{value}' is not valid. Valid: none, left, right, both."),
  };

  private static void CheckIndex(int index, int count, string where, string verb)
  {
    if (index < 0 || index >= count)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: index {index} is out of range (0-{count - 1}). Nothing was {verb}.");
  }

  private static void Guard(string setName, string verb, Action action)
  {
    try
    {
      action();
    }
    catch (JsonRpcDispatchException)
    {
      throw;
    }
    catch (Exception exception)
    {
      throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"Band set '{setName}': {exception.Message} Nothing was {verb}.");
    }
  }

  private static Dictionary<string, object?> DescribeBandSet(BandSetStyle set, string view, Transaction transaction)
  {
    List<Dictionary<string, object?>> Describe(IEnumerable<BandSetItem> items) => items.Select((item, index) =>
    {
      var styleId = item.BandStyleId;
      var entry = new Dictionary<string, object?>
      {
        ["index"] = index,
        ["bandType"] = BandKinds.FirstOrDefault(kind => kind.Type == item.BandType)?.Name ?? item.BandType.ToString(),
        ["bandStyle"] = !styleId.IsNull && transaction.GetObject(styleId, OpenMode.ForRead) is StyleBase style ? style.Name : null,
        ["gap"] = item.Gap,
        ["showLabels"] = item.ShowLabels,
        ["weeding"] = item.Weeding,
        ["staggerLabels"] = item.StaggerLabel.ToString().ToLowerInvariant(),
        ["staggerLineHeight"] = item.StaggerLineHeight,
      };
      switch (item)
      {
        case ProfileViewBandSetItem profileItem:
          entry["majorInterval"] = profileItem.MajorInterval;
          entry["minorInterval"] = profileItem.MinorInterval;
          entry["labelAtStart"] = profileItem.LabelAtStartStation;
          entry["labelAtEnd"] = profileItem.LabelAtEndStation;
          break;
        case SectionViewBandSetItem sectionItem:
          entry["majorInterval"] = sectionItem.MajorInterval;
          entry["minorInterval"] = sectionItem.MinorInterval;
          entry["labelAtStart"] = sectionItem.LabelAtStartOffset;
          entry["labelAtEnd"] = sectionItem.LabelAtEndOffset;
          break;
      }
      return entry;
    }).ToList();

    List<Dictionary<string, object?>> top;
    List<Dictionary<string, object?>> bottom;
    if (set is ProfileViewBandSetStyle profileSet)
    {
      using var topItems = profileSet.GetTopBandSetItems();
      using var bottomItems = profileSet.GetBottomBandSetItems();
      top = Describe(ItemsOf(topItems));
      bottom = Describe(ItemsOf(bottomItems));
    }
    else
    {
      var sectionSet = (SectionViewBandSetStyle)set;
      using var topItems = sectionSet.GetTopBandSetItems();
      using var bottomItems = sectionSet.GetBottomBandSetItems();
      top = Describe(ItemsOf(topItems));
      bottom = Describe(ItemsOf(bottomItems));
    }

    return new Dictionary<string, object?>
    {
      ["viewType"] = view,
      ["name"] = set.Name,
      ["handle"] = CivilObjectUtils.GetHandle(set),
      ["description"] = set.Description,
      ["matchIncrementToGridIntervals"] = set.MatchIncrementToGridIntervals,
      ["top"] = top,
      ["bottom"] = bottom,
    };
  }

  private static string ViewOf(string value) => value.ToLowerInvariant() switch
  {
    "profile" => "profile",
    "section" => "section",
    _ => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"viewType '{value}' is not valid. Valid: profile, section."),
  };

  private static IEnumerable<ObjectId> BandSetIds(CivilDocument civilDoc, string view) =>
    StyleEditCommands.ObjectStyleIds(civilDoc, view == "profile" ? "profile_view_band_set" : "section_view_band_set");

  private static BandSetStyle FindBandSet(CivilDocument civilDoc, Transaction transaction, string view, string name, OpenMode mode)
  {
    var sets = StyleEditCommands.OpenAll(BandSetIds(civilDoc, view), transaction);
    var match = sets.FirstOrDefault(set => string.Equals(set.Name, name, StringComparison.OrdinalIgnoreCase))
      ?? throw ResponseShapes.NotFound($"{view} view band set", name, sets.Select(set => set.Name));
    return CivilObjectUtils.GetRequiredObject<BandSetStyle>(transaction, match.ObjectId, mode);
  }
}
