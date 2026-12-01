using System.Text.Json.Nodes;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using Autodesk.Civil.DatabaseServices.Styles;

namespace Civil3DMcpPlugin;

/// <summary>
/// Alignment and profile label sets (AlignmentLabelSetStyle / ProfileLabelSetStyle): read, create (Add or
/// CopyAsSibling), edit their items (label style per type, station increments, geometry points) and apply them.
/// Alignments take a set with Alignment.ImportLabelSet; profiles have no equivalent in the .NET or COM API, so the
/// set is applied by creating its label groups in one profile view (ProfileStationLabelGroup.CreateMajor, ...).
/// Every member was checked in the AeccDbMgd 2026 metadata.
/// </summary>
public static class LabelSetCommands
{
  private enum AddMode { Plain, Minor, Crest, Sag }

  private sealed record ItemKind(string Name, LabelStyleType Type, Func<LabelStylesRoot, LabelStyleCollection> Styles, AddMode Mode = AddMode.Plain);

  private static readonly ItemKind[] AlignmentKinds =
  {
    new("major_station", LabelStyleType.AlignmentMajorStation, root => root.AlignmentLabelStyles.MajorStationLabelStyles),
    new("minor_station", LabelStyleType.AlignmentMinorStation, root => root.AlignmentLabelStyles.MinorStationLabelStyles, AddMode.Minor),
    new("geometry_point", LabelStyleType.AlignmentGeometryPoint, root => root.AlignmentLabelStyles.GeometryPointLabelStyles),
    new("profile_geometry_point", LabelStyleType.AlignmentProfileGeometryPoint, root => root.AlignmentLabelStyles.VerticalGeometryPointLabelStyles),
    new("station_equation", LabelStyleType.AlignmentStationEquation, root => root.AlignmentLabelStyles.StationEquationLabelStyles),
    new("design_speed", LabelStyleType.AlignmentDesignSpeed, root => root.AlignmentLabelStyles.DesignSpeedLabelStyles),
    new("superelevation_critical_points", LabelStyleType.AlignmentSuperelevationCriticalPoints, root => root.AlignmentLabelStyles.SuperelevationCriticalPointsLabelStyles),
  };

  private static readonly ItemKind[] ProfileKinds =
  {
    new("major_station", LabelStyleType.ProfileMajorStation, root => root.ProfileLabelStyles.MajorStationLabelStyles),
    new("minor_station", LabelStyleType.ProfileMinorStation, root => root.ProfileLabelStyles.MinorStationLabelStyles, AddMode.Minor),
    new("horizontal_geometry_point", LabelStyleType.ProfileHorizontalGeometryPoint, root => root.ProfileLabelStyles.HorizontalGeometryPointLabelStyles),
    new("grade_break", LabelStyleType.ProfileGradeBreaks, root => root.ProfileLabelStyles.GradeBreakLabelStyles),
    new("line", LabelStyleType.ProfileLine, root => root.ProfileLabelStyles.LineLabelStyles),
    new("curve", LabelStyleType.ProfileCurve, root => root.ProfileLabelStyles.CurveLabelStyles),
    new("crest_curve", LabelStyleType.ProfileCrestCurve, root => root.ProfileLabelStyles.CurveLabelStyles, AddMode.Crest),
    new("sag_curve", LabelStyleType.ProfileSagCurve, root => root.ProfileLabelStyles.CurveLabelStyles, AddMode.Sag),
  };

  private const int MaxItems = 50;

  public static Task<object?> GetLabelSetAsync(JsonObject? parameters)
  {
    var setType = SetTypeOf(PluginRuntime.GetRequiredString(parameters, "setType"));
    var name = PluginRuntime.GetRequiredString(parameters, "name");

    return CivilExecution.ReadAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (CivilDocument)civilDocObject;
      return Describe(FindSet(civilDoc, transaction, setType, name, OpenMode.ForRead), setType, transaction);
    });
  }

  public static Task<object?> CreateLabelSetAsync(JsonObject? parameters)
  {
    var setType = SetTypeOf(PluginRuntime.GetRequiredString(parameters, "setType"));
    var newName = PluginRuntime.GetRequiredString(parameters, "newName");
    var baseSet = PluginRuntime.GetOptionalString(parameters, "baseSet");
    var description = PluginRuntime.GetOptionalString(parameters, "description");
    var items = ReadItems(parameters, "items");
    if (baseSet == null && items == null)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Give 'baseSet' (copy an existing set) and/or 'items' (the set's contents).");

    return CivilExecution.WriteAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (CivilDocument)civilDocObject;
      var sets = StyleEditCommands.OpenAll(SetIds(civilDoc, setType), transaction);
      if (sets.Any(set => string.Equals(set.Name, newName, StringComparison.OrdinalIgnoreCase)))
        throw new JsonRpcDispatchException("CIVIL3D.CONFLICT", $"{setType} label set '{newName}' already exists. Nothing was created.");
      var resolved = items == null ? null : ResolveItems(items, setType, civilDoc, transaction, "created");

      ObjectId newId;
      if (baseSet != null)
      {
        var source = sets.FirstOrDefault(set => string.Equals(set.Name, baseSet, StringComparison.OrdinalIgnoreCase))
          ?? throw ResponseShapes.NotFound($"{setType} label set", baseSet, sets.Select(set => set.Name));
        newId = source.CopyAsSibling(newName);
      }
      else
      {
        newId = setType == "alignment"
          ? civilDoc.Styles.LabelSetStyles.AlignmentLabelSetStyles.Add(newName)
          : civilDoc.Styles.LabelSetStyles.ProfileLabelSetStyles.Add(newName);
      }

      var created = CivilObjectUtils.GetRequiredObject<BaseLabelSetStyle>(transaction, newId, OpenMode.ForWrite);
      if (description != null) created.Description = description;
      if (resolved != null) ReplaceItems(created, resolved, "created");
      var result = Describe(created, setType, transaction);
      result["baseSet"] = baseSet;
      return result;
    });
  }

  public static Task<object?> EditLabelSetAsync(JsonObject? parameters)
  {
    var setType = SetTypeOf(PluginRuntime.GetRequiredString(parameters, "setType"));
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var description = PluginRuntime.GetOptionalString(parameters, "description");
    var items = ReadItems(parameters, "items");
    var itemEdits = ReadItems(parameters, "itemEdits");
    if (items != null && itemEdits != null)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Give 'items' (replace every item) or 'itemEdits' (change items by index), not both.");
    if (items == null && itemEdits == null && description == null)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Provide items, itemEdits or description.");

    return CivilExecution.WriteAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (CivilDocument)civilDocObject;
      var set = FindSet(civilDoc, transaction, setType, name, OpenMode.ForWrite);
      if (items != null) ReplaceItems(set, ResolveItems(items, setType, civilDoc, transaction, "changed"), "changed");
      if (itemEdits != null) EditItems(set, itemEdits, setType, civilDoc, transaction);
      if (description != null) set.Description = description;
      var result = Describe(set, setType, transaction);
      result["isUsed"] = set.IsUsed;
      return result;
    });
  }

  public static Task<object?> ApplyLabelSetAsync(JsonObject? parameters)
  {
    var setType = SetTypeOf(PluginRuntime.GetRequiredString(parameters, "setType"));
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetOptionalString(parameters, "profileName");
    var profileViewName = PluginRuntime.GetOptionalString(parameters, "profileViewName");
    var replaceExisting = PluginRuntime.GetOptionalBool(parameters, "replaceExisting") ?? true;
    if (setType == "profile" && (profileName == null || profileViewName == null))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "A profile label set needs profileName and profileViewName (profile labels live in a profile view).");

    return CivilExecution.WriteAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (CivilDocument)civilDocObject;
      var set = FindSet(civilDoc, transaction, setType, name, OpenMode.ForRead);
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      if (setType == "alignment")
      {
        alignment.UpgradeOpen();
        alignment.ImportLabelSet(set.ObjectId);
        return new Dictionary<string, object?>
        {
          ["setType"] = setType,
          ["labelSet"] = set.Name,
          ["alignment"] = alignment.Name,
          ["applied"] = true,
        };
      }
      return ApplyProfileSet((ProfileLabelSetStyle)set, alignment, profileName!, profileViewName!, replaceExisting, transaction);
    });
  }

  // One profile label group by type, without a label set: the "label by action" path.
  public static Task<object?> AddProfileLabelAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");
    var profileViewName = PluginRuntime.GetRequiredString(parameters, "profileViewName");
    var labelType = PluginRuntime.GetRequiredString(parameters, "labelType");
    var labelStyle = PluginRuntime.GetRequiredString(parameters, "labelStyle");
    var increment = PluginRuntime.GetOptionalDouble(parameters, "increment");
    var kind = ProfileKinds.FirstOrDefault(candidate => string.Equals(candidate.Name, labelType, StringComparison.OrdinalIgnoreCase))
      ?? throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"labelType '{labelType}' is not valid. Valid: {string.Join(", ", ProfileKinds.Select(candidate => candidate.Name))}.");
    if ((kind.Type is LabelStyleType.ProfileMajorStation or LabelStyleType.ProfileMinorStation) && increment is not > 0)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{kind.Name} labels need 'increment' (> 0, drawing units).");

    return CivilExecution.WriteAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (CivilDocument)civilDocObject;
      var where = $"profile_label_add {kind.Name}";
      var (styleId, styleName) = ResolveLabelStyle(kind, labelStyle, civilDoc, transaction, where, "created");
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var profile = CivilObjectUtils.FindProfileByName(alignment, transaction, profileName, OpenMode.ForRead);
      var view = FindProfileView(alignment, profileViewName, transaction);

      var created = new List<Dictionary<string, object?>>();
      void Add(string type, ObjectId groupId) => created.Add(new Dictionary<string, object?>
      {
        ["type"] = type,
        ["labelStyle"] = styleName,
        ["handle"] = groupId.Handle.ToString(),
      });

      try
      {
        switch (kind.Type)
        {
          case LabelStyleType.ProfileMajorStation:
            Add(kind.Name, ProfileStationLabelGroup.CreateMajor(view.ObjectId, profile.ObjectId, styleId, increment!.Value));
            break;
          case LabelStyleType.ProfileMinorStation:
            var majors = ProfileLabelGroup.GetAvailableLabelGroupIds(
              Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(ProfileStationLabelGroup)), view.ObjectId, profile.ObjectId, true)
              .Cast<ObjectId>().Where(id => !id.IsErased).ToList();
            if (majors.Count == 0)
              throw new JsonRpcDispatchException(
                "CIVIL3D.INVALID_INPUT",
                $"Profile '{profile.Name}' has no major station labels in view '{view.Name}'; add a major_station label first. Nothing was created.");
            Add(kind.Name, ProfileMinorStationLabelGroup.Create(styleId, majors[^1], increment!.Value));
            break;
          case LabelStyleType.ProfileHorizontalGeometryPoint:
            Add(kind.Name, ProfileHorizontalGeometryPointLabelGroup.Create(view.ObjectId, profile.ObjectId, styleId));
            break;
          case LabelStyleType.ProfileGradeBreaks:
            Add(kind.Name, ProfilePVILabelGroup.Create(view.ObjectId, profile.ObjectId, styleId));
            break;
          case LabelStyleType.ProfileLine:
            Add(kind.Name, ProfileLineLabelGroup.Create(view.ObjectId, profile.ObjectId, styleId));
            break;
          case LabelStyleType.ProfileCrestCurve:
            Add(kind.Name, ProfileCrestCurveLabelGroup.Create(view.ObjectId, profile.ObjectId, styleId));
            break;
          case LabelStyleType.ProfileSagCurve:
            Add(kind.Name, ProfileSagCurveLabelGroup.Create(view.ObjectId, profile.ObjectId, styleId));
            break;
          default:
            Add("crest_curve", ProfileCrestCurveLabelGroup.Create(view.ObjectId, profile.ObjectId, styleId));
            Add("sag_curve", ProfileSagCurveLabelGroup.Create(view.ObjectId, profile.ObjectId, styleId));
            break;
        }
      }
      catch (JsonRpcDispatchException)
      {
        throw;
      }
      catch (Exception exception)
      {
        throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"{where} '{styleName}' failed: {exception.Message} Nothing was created.");
      }

      return new Dictionary<string, object?>
      {
        ["alignment"] = alignment.Name,
        ["profile"] = profile.Name,
        ["profileView"] = view.Name,
        ["created"] = created,
      };
    });
  }

  private static ProfileView FindProfileView(Alignment alignment, string profileViewName, Transaction transaction)
  {
    var views = new List<ProfileView>();
    foreach (ObjectId id in alignment.GetProfileViewIds())
      views.Add(CivilObjectUtils.GetRequiredObject<ProfileView>(transaction, id, OpenMode.ForRead));
    return views.FirstOrDefault(candidate => string.Equals(candidate.Name, profileViewName, StringComparison.OrdinalIgnoreCase))
      ?? throw ResponseShapes.NotFound($"Profile view of alignment '{alignment.Name}'", profileViewName, views.Select(candidate => candidate.Name));
  }

  internal static Dictionary<string, object?> ApplyProfileSet(
    ProfileLabelSetStyle set, Alignment alignment, string profileName, string profileViewName, bool replaceExisting, Transaction transaction)
  {
    var profile = CivilObjectUtils.FindProfileByName(alignment, transaction, profileName, OpenMode.ForRead);
    var view = FindProfileView(alignment, profileViewName, transaction);

    var removed = 0;
    if (replaceExisting)
    {
      var existing = ProfileLabelGroup.GetAvailableLabelGroupIds(
        Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(ProfileLabelGroup)), view.ObjectId, profile.ObjectId, true);
      foreach (ObjectId id in existing)
      {
        if (id.IsErased) continue;
        transaction.GetObject(id, OpenMode.ForWrite).Erase();
        removed++;
      }
    }

    var created = new List<Dictionary<string, object?>>();
    var skipped = new List<string>();
    ObjectId lastMajor = ObjectId.Null;
    foreach (var item in set)
    {
      var styleId = item.LabelStyleId;
      var styleName = item.LabelStyleName;
      void Add(string type, ObjectId groupId) => created.Add(new Dictionary<string, object?>
      {
        ["type"] = type,
        ["labelStyle"] = styleName,
        ["handle"] = groupId.Handle.ToString(),
      });

      try
      {
        switch (item.LabelStyleType)
        {
          case LabelStyleType.ProfileMajorStation:
            lastMajor = ProfileStationLabelGroup.CreateMajor(view.ObjectId, profile.ObjectId, styleId, item.Increment);
            Add("major_station", lastMajor);
            break;
          case LabelStyleType.ProfileMinorStation:
            if (lastMajor.IsNull) { skipped.Add($"minor_station '{styleName}': no major station item before it"); break; }
            Add("minor_station", ProfileMinorStationLabelGroup.Create(styleId, lastMajor, item.Increment));
            break;
          case LabelStyleType.ProfileHorizontalGeometryPoint:
            Add("horizontal_geometry_point", ProfileHorizontalGeometryPointLabelGroup.Create(view.ObjectId, profile.ObjectId, styleId));
            break;
          case LabelStyleType.ProfileGradeBreaks:
            Add("grade_break", ProfilePVILabelGroup.Create(view.ObjectId, profile.ObjectId, styleId));
            break;
          case LabelStyleType.ProfileLine:
            Add("line", ProfileLineLabelGroup.Create(view.ObjectId, profile.ObjectId, styleId));
            break;
          case LabelStyleType.ProfileCrestCurve:
            Add("crest_curve", ProfileCrestCurveLabelGroup.Create(view.ObjectId, profile.ObjectId, styleId));
            break;
          case LabelStyleType.ProfileSagCurve:
            Add("sag_curve", ProfileSagCurveLabelGroup.Create(view.ObjectId, profile.ObjectId, styleId));
            break;
          case LabelStyleType.ProfileCurve:
            Add("crest_curve", ProfileCrestCurveLabelGroup.Create(view.ObjectId, profile.ObjectId, styleId));
            Add("sag_curve", ProfileSagCurveLabelGroup.Create(view.ObjectId, profile.ObjectId, styleId));
            break;
          default:
            skipped.Add($"{item.LabelStyleType} '{styleName}': no label group for this type");
            break;
        }
      }
      catch (Exception exception)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.API_ERROR",
          $"Applying '{set.Name}' item {item.LabelStyleType} '{styleName}' failed: {exception.Message} Nothing was applied.");
      }
    }

    return new Dictionary<string, object?>
    {
      ["setType"] = "profile",
      ["labelSet"] = set.Name,
      ["alignment"] = alignment.Name,
      ["profile"] = profile.Name,
      ["profileView"] = view.Name,
      ["removedLabelGroups"] = removed,
      ["created"] = created,
      ["skipped"] = skipped,
      ["note"] = "Weeding, stagger and dimension anchor of the set items are not copied to the label groups (no API for it).",
    };
  }

  // ─── items ────────────────────────────────────────────────────────────────

  private static List<JsonObject>? ReadItems(JsonObject? parameters, string key)
  {
    var items = (PluginRuntime.GetParameter(parameters, key) as JsonArray)?.OfType<JsonObject>().ToList();
    if (items is { Count: > MaxItems })
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"'{key}' takes at most {MaxItems} entries.");
    return items;
  }

  private sealed record ResolvedItem(ItemKind Kind, ObjectId StyleId, string StyleName, JsonObject Spec);

  // Resolves every item before the set is touched, so an unknown type or style leaves it as it was.
  private static List<ResolvedItem> ResolveItems(List<JsonObject> items, string setType, CivilDocument civilDoc, Transaction transaction, string verb)
  {
    var kinds = KindsOf(setType);
    var result = new List<ResolvedItem>();
    var sawMajor = false;
    for (var index = 0; index < items.Count; index++)
    {
      var spec = items[index];
      var where = $"items[{index}]";
      var typeName = PluginRuntime.GetRequiredString(spec, "type");
      var kind = kinds.FirstOrDefault(candidate => string.Equals(candidate.Name, typeName, StringComparison.OrdinalIgnoreCase))
        ?? throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"{where}: '{typeName}' is not a {setType} label set item type. Valid: {string.Join(", ", kinds.Select(candidate => candidate.Name))}. Nothing was {verb}.");
      if (kind.Mode == AddMode.Minor && !sawMajor)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: a minor_station item goes after the major_station item it belongs to. Nothing was {verb}.");
      if (kind.Name == "major_station") sawMajor = true;
      var (styleId, styleName) = ResolveLabelStyle(kind, PluginRuntime.GetRequiredString(spec, "labelStyle"), civilDoc, transaction, where, verb);
      ValidateItemSpec(spec, kind, setType, where);
      result.Add(new ResolvedItem(kind, styleId, styleName, spec));
    }
    return result;
  }

  private static (ObjectId Id, string Name) ResolveLabelStyle(ItemKind kind, string name, CivilDocument civilDoc, Transaction transaction, string where, string verb)
  {
    var styles = new List<StyleBase>();
    foreach (ObjectId id in kind.Styles(civilDoc.Styles.LabelStyles))
      styles.Add(CivilObjectUtils.GetRequiredObject<StyleBase>(transaction, id, OpenMode.ForRead));
    var match = styles.FirstOrDefault(style => string.Equals(style.Name, name, StringComparison.OrdinalIgnoreCase))
      ?? throw new JsonRpcDispatchException(
        "CIVIL3D.OBJECT_NOT_FOUND",
        $"{where}: {kind.Name} label style '{name}' was not found. {ResponseShapes.FormatAvailable(styles.Select(style => style.Name))} Nothing was {verb}.");
    return (match.ObjectId, match.Name);
  }

  private static void ReplaceItems(BaseLabelSetStyle set, List<ResolvedItem> items, string verb)
  {
    try
    {
      while (set.Count > 0) set.RemoveAt(set.Count - 1);
      BaseLabelSetItem? lastMajor = null;
      foreach (var item in items)
      {
        switch (item.Kind.Mode)
        {
          case AddMode.Minor:
            set.Add(lastMajor!, item.StyleId);
            break;
          case AddMode.Crest:
            ((ProfileLabelSetStyle)set).AddCrestCurve(item.StyleId);
            break;
          case AddMode.Sag:
            ((ProfileLabelSetStyle)set).AddSagCurve(item.StyleId);
            break;
          default:
            set.Add(item.StyleId);
            break;
        }
        if (item.Kind.Name == "major_station") lastMajor = ItemsOf(set).Last(candidate => candidate.LabelStyleType == item.Kind.Type);
      }

      // Items are matched to the request by type and order: Civil 3D may place a minor station next to its major.
      var placed = ItemsOf(set);
      foreach (var group in items.GroupBy(item => item.Kind.Type))
      {
        var targets = placed.Where(candidate => candidate.LabelStyleType == group.Key).ToList();
        var index = 0;
        foreach (var item in group)
        {
          if (index < targets.Count) ApplyItemProps(targets[index], item.Spec, item.Kind);
          index++;
        }
      }
    }
    catch (JsonRpcDispatchException)
    {
      throw;
    }
    catch (Exception exception)
    {
      throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"Label set '{set.Name}': {exception.Message} Nothing was {verb}.");
    }
  }

  private static void EditItems(BaseLabelSetStyle set, List<JsonObject> edits, string setType, CivilDocument civilDoc, Transaction transaction)
  {
    var kinds = KindsOf(setType);
    var placed = ItemsOf(set);
    var planned = new List<(BaseLabelSetItem Item, ItemKind? Kind, ObjectId? StyleId, JsonObject Spec)>();
    for (var index = 0; index < edits.Count; index++)
    {
      var spec = edits[index];
      var where = $"itemEdits[{index}]";
      var itemIndex = PluginRuntime.GetOptionalInt(spec, "index")
        ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: 'index' is required.");
      if (itemIndex < 0 || itemIndex >= placed.Count)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: index {itemIndex} is out of range (0-{placed.Count - 1}). Nothing was changed.");
      var item = placed[itemIndex];
      var kind = kinds.FirstOrDefault(candidate => candidate.Type == item.LabelStyleType);
      ObjectId? styleId = null;
      var styleName = PluginRuntime.GetOptionalString(spec, "labelStyle");
      if (styleName != null)
      {
        if (kind == null)
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: item {itemIndex} is a {item.LabelStyleType} item; its label style cannot be changed here. Nothing was changed.");
        styleId = ResolveLabelStyle(kind, styleName, civilDoc, transaction, where, "changed").Id;
      }
      if (kind != null) ValidateItemSpec(spec, kind, setType, where);
      planned.Add((item, kind, styleId, spec));
    }

    try
    {
      foreach (var (item, kind, styleId, spec) in planned)
      {
        if (styleId.HasValue) item.LabelStyleId = styleId.Value;
        ApplyItemProps(item, spec, kind);
      }
    }
    catch (JsonRpcDispatchException)
    {
      throw;
    }
    catch (Exception exception)
    {
      throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"Label set '{set.Name}': {exception.Message} Nothing was changed.");
    }
  }

  private static readonly string[] ProfileOnlyProps = { "weeding", "staggerLabels", "staggerLineHeight1", "staggerLineHeight2", "dimensionAnchor", "dimensionAnchorValue" };

  private static void ValidateItemSpec(JsonObject spec, ItemKind kind, string setType, string where)
  {
    if (setType == "alignment")
    {
      var misplaced = ProfileOnlyProps.Where(spec.ContainsKey).ToList();
      if (misplaced.Count > 0)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: {string.Join(", ", misplaced)} only apply to profile label sets.");
    }
    var increment = PluginRuntime.GetOptionalDouble(spec, "increment");
    if (increment.HasValue)
    {
      if (kind.Name != "major_station" && kind.Name != "minor_station")
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: 'increment' only applies to major_station and minor_station items.");
      if (increment.Value <= 0) throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: increment must be positive.");
    }
    if (spec.ContainsKey("geometryPoints"))
    {
      var names = GeometryPointNames(kind, setType)
        ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: 'geometryPoints' only applies to geometry point items.");
      foreach (var point in StringList(spec, "geometryPoints"))
      {
        if (!names.Contains(point, StringComparer.OrdinalIgnoreCase))
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{where}: geometry point '{point}' is not valid. Valid: {string.Join(", ", names)}.");
      }
    }
    var stagger = PluginRuntime.GetOptionalString(spec, "staggerLabels");
    if (stagger != null) BandStyleCommands.ParseStagger(stagger);
    var anchor = PluginRuntime.GetOptionalString(spec, "dimensionAnchor");
    if (anchor != null) ParseAnchor(anchor, where);
  }

  private static IReadOnlyList<string>? GeometryPointNames(ItemKind kind, string setType) => (setType, kind.Name) switch
  {
    ("alignment", "geometry_point") => Enum.GetNames<AlignmentPointType>(),
    ("alignment", "profile_geometry_point") => Enum.GetNames<ProfilePointType>(),
    ("profile", "horizontal_geometry_point") => Enum.GetNames<AlignmentPointType>(),
    _ => null,
  };

  private static void ApplyItemProps(BaseLabelSetItem item, JsonObject spec, ItemKind? kind)
  {
    var increment = PluginRuntime.GetOptionalDouble(spec, "increment");
    var points = spec.ContainsKey("geometryPoints") ? StringList(spec, "geometryPoints") : null;
    switch (item)
    {
      case AlignmentLabelSetItem alignmentItem:
        if (increment.HasValue) alignmentItem.Increment = increment.Value;
        if (points != null && kind?.Name == "geometry_point") alignmentItem.SetLabeledAlignmentGeometryPoints(PointFlags<AlignmentPointType>(points));
        if (points != null && kind?.Name == "profile_geometry_point") alignmentItem.SetLabeledProfileGeometryPoints(PointFlags<ProfilePointType>(points));
        break;
      case ProfileLabelSetItem profileItem:
        if (increment.HasValue) profileItem.Increment = increment.Value;
        if (points != null) profileItem.SetLabeledAlignmentGeometryPoints(PointFlags<AlignmentPointType>(points));
        var weeding = PluginRuntime.GetOptionalDouble(spec, "weeding");
        if (weeding.HasValue) profileItem.Weeding = weeding.Value;
        var stagger = PluginRuntime.GetOptionalString(spec, "staggerLabels");
        if (stagger != null) profileItem.StaggerLabel = BandStyleCommands.ParseStagger(stagger);
        var height1 = PluginRuntime.GetOptionalDouble(spec, "staggerLineHeight1");
        if (height1.HasValue) profileItem.StaggerLineHeight1 = height1.Value;
        var height2 = PluginRuntime.GetOptionalDouble(spec, "staggerLineHeight2");
        if (height2.HasValue) profileItem.StaggerLineHeight2 = height2.Value;
        var anchor = PluginRuntime.GetOptionalString(spec, "dimensionAnchor");
        if (anchor != null) profileItem.DimensionAnchorOption = ParseAnchor(anchor, "dimensionAnchor");
        var anchorValue = PluginRuntime.GetOptionalDouble(spec, "dimensionAnchorValue");
        if (anchorValue.HasValue) profileItem.DimensionAnchorValue = anchorValue.Value;
        break;
    }
  }

  private static Dictionary<TEnum, bool> PointFlags<TEnum>(IEnumerable<string> labeled) where TEnum : struct, Enum
  {
    var set = labeled.ToHashSet(StringComparer.OrdinalIgnoreCase);
    return Enum.GetValues<TEnum>().Distinct().ToDictionary(value => value, value => set.Contains(value.ToString()));
  }

  private static DimensionAnchorType ParseAnchor(string value, string where) => value.ToLowerInvariant() switch
  {
    "fixed_elevation" => DimensionAnchorType.FixedElevation,
    "distance_above" => DimensionAnchorType.DistanceAbove,
    "distance_below" => DimensionAnchorType.DistanceBelow,
    "graph_view_top" => DimensionAnchorType.GraphViewTop,
    "graph_view_bottom" => DimensionAnchorType.GraphViewBottom,
    _ => throw new JsonRpcDispatchException(
      "CIVIL3D.INVALID_INPUT",
      $"{where}: dimensionAnchor '{value}' is not valid. Valid: fixed_elevation, distance_above, distance_below, graph_view_top, graph_view_bottom."),
  };

  private static List<string> StringList(JsonObject spec, string key) =>
    (PluginRuntime.GetParameter(spec, key) as JsonArray)?.Select(node => node?.GetValue<string>()).Where(text => !string.IsNullOrWhiteSpace(text)).Select(text => text!).ToList()
    ?? new List<string>();

  // ─── describe / lookup ────────────────────────────────────────────────────

  private static List<BaseLabelSetItem> ItemsOf(BaseLabelSetStyle set)
  {
    var result = new List<BaseLabelSetItem>();
    switch (set)
    {
      case AlignmentLabelSetStyle alignmentSet:
        foreach (var item in alignmentSet) result.Add(item);
        break;
      case ProfileLabelSetStyle profileSet:
        foreach (var item in profileSet) result.Add(item);
        break;
    }
    return result;
  }

  private static Dictionary<string, object?> Describe(BaseLabelSetStyle set, string setType, Transaction transaction)
  {
    var kinds = KindsOf(setType);
    var items = new List<Dictionary<string, object?>>();
    var index = 0;
    foreach (var item in ItemsOf(set))
    {
      var kind = kinds.FirstOrDefault(candidate => candidate.Type == item.LabelStyleType);
      var entry = new Dictionary<string, object?>
      {
        ["index"] = index++,
        ["type"] = kind?.Name ?? item.LabelStyleType.ToString(),
        ["labelStyle"] = Safe(() => item.LabelStyleName),
      };
      switch (item)
      {
        case AlignmentLabelSetItem alignmentItem:
          if (kind?.Name is "major_station" or "minor_station") entry["increment"] = Safe(() => (double?)alignmentItem.Increment);
          if (kind?.Name == "geometry_point") entry["geometryPoints"] = Labeled(Safe(() => alignmentItem.GetLabeledAlignmentGeometryPoints()));
          if (kind?.Name == "profile_geometry_point") entry["geometryPoints"] = Labeled(Safe(() => alignmentItem.GetLabeledProfileGeometryPoints()));
          break;
        case ProfileLabelSetItem profileItem:
          if (kind?.Name is "major_station" or "minor_station") entry["increment"] = Safe(() => (double?)profileItem.Increment);
          if (kind?.Name == "horizontal_geometry_point") entry["geometryPoints"] = Labeled(Safe(() => profileItem.GetLabeledAlignmentGeometryPoints()));
          entry["weeding"] = Safe(() => (double?)profileItem.Weeding);
          entry["staggerLabels"] = Safe(() => profileItem.StaggerLabel.ToString().ToLowerInvariant());
          entry["dimensionAnchor"] = Safe(() => profileItem.DimensionAnchorOption.ToString());
          break;
      }
      items.Add(entry);
    }

    return new Dictionary<string, object?>
    {
      ["setType"] = setType,
      ["name"] = set.Name,
      ["handle"] = CivilObjectUtils.GetHandle(set),
      ["description"] = set.Description,
      ["items"] = items,
    };
  }

  private static List<string>? Labeled<TEnum>(Dictionary<TEnum, bool>? flags) where TEnum : notnull =>
    flags?.Where(pair => pair.Value).Select(pair => pair.Key.ToString()!).ToList();

  private static ItemKind[] KindsOf(string setType) => setType == "alignment" ? AlignmentKinds : ProfileKinds;

  private static string SetTypeOf(string value) => value.ToLowerInvariant() switch
  {
    "alignment" => "alignment",
    "profile" => "profile",
    _ => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"setType '{value}' is not valid. Valid: alignment, profile."),
  };

  private static IEnumerable<ObjectId> SetIds(CivilDocument civilDoc, string setType) =>
    StyleEditCommands.ObjectStyleIds(civilDoc, setType == "alignment" ? "alignment_label_set" : "profile_label_set");

  private static BaseLabelSetStyle FindSet(CivilDocument civilDoc, Transaction transaction, string setType, string name, OpenMode mode)
  {
    var sets = StyleEditCommands.OpenAll(SetIds(civilDoc, setType), transaction);
    var match = sets.FirstOrDefault(set => string.Equals(set.Name, name, StringComparison.OrdinalIgnoreCase))
      ?? throw ResponseShapes.NotFound($"{setType} label set", name, sets.Select(set => set.Name));
    return CivilObjectUtils.GetRequiredObject<BaseLabelSetStyle>(transaction, match.ObjectId, mode);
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
}
