using System.Text.Json.Nodes;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil.DatabaseServices;
using AcEntity = Autodesk.AutoCAD.DatabaseServices.Entity;

namespace Civil3DMcpPlugin;

/// <summary>
/// Editing commands for Civil 3D vertical profiles and profile views:
/// add_pvi, delete_pvi, add_curve, set_grade, get_elevation,
/// check_k_values, profile_view_create, profile_view_band_set.
/// </summary>
public static class ProfileEditCommands
{
  // ─── profileAddPvi ────────────────────────────────────────────────────────

  public static Task<object?> AddPviAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");
    var station = PluginRuntime.GetRequiredDouble(parameters, "station");
    var elevation = PluginRuntime.GetRequiredDouble(parameters, "elevation");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var profile = CivilObjectUtils.FindProfileByName(alignment, transaction, profileName, OpenMode.ForWrite);
      AlignmentProfileHelpers.EnsureLayoutProfile(profile);
      AlignmentProfileHelpers.EnsureStationOnAlignment(station, alignment);
      var (existing, _, distance) = AlignmentProfileHelpers.NearestPvi(profile, station);
      if (existing != null && distance <= AlignmentProfileHelpers.DefaultPviTolerance)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"Profile '{profile.Name}' already has a PVI at station {existing.RawStation:0.###} (elevation {existing.Elevation:0.###}). Use edit_pvi to change it.");
      }

      profile.PVIs.AddPVI(station, elevation);

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["profileName"] = profile.Name,
        ["station"] = station,
        ["elevation"] = elevation,
        ["pviCount"] = profile.PVIs.Count,
        ["success"] = true,
      };
    });
  }

  // ─── profileDeletePvi ─────────────────────────────────────────────────────

  public static Task<object?> DeletePviAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");
    var station = PluginRuntime.GetRequiredDouble(parameters, "station");
    var tolerance = ReadTolerance(parameters);

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var profile = CivilObjectUtils.FindProfileByName(alignment, transaction, profileName, OpenMode.ForWrite);
      AlignmentProfileHelpers.EnsureLayoutProfile(profile);

      var targetPvi = AlignmentProfileHelpers.RequirePviAt(profile, station, tolerance);
      var deletedStation = targetPvi.RawStation;
      var deletedElevation = targetPvi.Elevation;
      profile.PVIs.RemoveAt(targetPvi.RawStation, targetPvi.Elevation);

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["profileName"] = profile.Name,
        ["requestedStation"] = station,
        ["deletedStation"] = deletedStation,
        ["deletedElevation"] = deletedElevation,
        ["pviCount"] = profile.PVIs.Count,
        ["success"] = true,
      };
    });
  }

  // ─── profileAddCurve ──────────────────────────────────────────────────────

  public static Task<object?> AddCurveAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");
    var pviStation = PluginRuntime.GetRequiredDouble(parameters, "pviStation");
    var length = PluginRuntime.GetOptionalDouble(parameters, "length");
    var k = PluginRuntime.GetOptionalDouble(parameters, "k");
    var curveType = PluginRuntime.GetOptionalString(parameters, "curveType") ?? "symmetric_parabola";
    var tolerance = ReadTolerance(parameters);
    if (length.HasValue == k.HasValue)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Pass exactly one of length or k.");
    if (length is <= 0 || k is <= 0)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "length and k must be greater than 0.");
    if (!string.Equals(curveType, "symmetric_parabola", StringComparison.OrdinalIgnoreCase))
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"Curve type '{curveType}' is not implemented; only symmetric_parabola is supported.");
    }

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var profile = CivilObjectUtils.FindProfileByName(alignment, transaction, profileName, OpenMode.ForWrite);
      AlignmentProfileHelpers.EnsureLayoutProfile(profile);

      var targetPvi = AlignmentProfileHelpers.RequirePviAt(profile, pviStation, tolerance);
      EnsureInteriorPvi(profile, targetPvi);
      if (AlignmentProfileHelpers.IsVerticalCurve(targetPvi.VerticalCurve))
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"PVI {targetPvi.RawStation:0.###} already has a vertical curve (L={targetPvi.VerticalCurve!.Length:0.###}). Use edit_pvi to change its length or K.");
      }
      var effectiveLength = length ?? k!.Value * Math.Abs(targetPvi.GradeOut - targetPvi.GradeIn) * 100.0;
      EnsureCurveFits(profile, targetPvi, effectiveLength);

      try
      {
        if (length.HasValue)
          profile.Entities.AddFreeSymmetricParabolaByPVIAndCurveLength(targetPvi, length.Value);
        else
          profile.Entities.AddFreeSymmetricParabolaByPVIAndK(targetPvi, k!.Value);
      }
      catch (Autodesk.AutoCAD.Runtime.Exception exception)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"Civil 3D rejected the curve at PVI {targetPvi.RawStation:0.###}: {exception.Message}");
      }

      var curve = AlignmentProfileHelpers.RequirePviAt(profile, targetPvi.RawStation, tolerance).VerticalCurve;
      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["profileName"] = profile.Name,
        ["pviStation"] = targetPvi.RawStation,
        ["curveLength"] = curve?.Length ?? effectiveLength,
        ["k"] = curve != null ? AlignmentProfileHelpers.KFromCurve(curve.Length, targetPvi.GradeIn, targetPvi.GradeOut) : k,
        ["curveType"] = curveType,
        ["success"] = true,
      };
    });
  }

  // ─── profileEditPvi ───────────────────────────────────────────────────────

  public static Task<object?> EditPviAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");
    var station = PluginRuntime.GetRequiredDouble(parameters, "station");
    var tolerance = ReadTolerance(parameters);
    var newStation = PluginRuntime.GetOptionalDouble(parameters, "newStation");
    var elevation = PluginRuntime.GetOptionalDouble(parameters, "elevation");
    var curveLength = PluginRuntime.GetOptionalDouble(parameters, "curveLength");
    var k = PluginRuntime.GetOptionalDouble(parameters, "k");
    if (!newStation.HasValue && !elevation.HasValue && !curveLength.HasValue && !k.HasValue)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "edit_pvi needs at least one of newStation, elevation, curveLength or k.");
    if (curveLength.HasValue && k.HasValue)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Pass curveLength or k, not both.");
    if (curveLength is <= 0 || k is <= 0)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "curveLength and k must be greater than 0.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var profile = CivilObjectUtils.FindProfileByName(alignment, transaction, profileName, OpenMode.ForWrite);
      AlignmentProfileHelpers.EnsureLayoutProfile(profile);
      var pvi = AlignmentProfileHelpers.RequirePviAt(profile, station, tolerance);
      var before = new Dictionary<string, object?> { ["station"] = pvi.RawStation, ["elevation"] = pvi.Elevation };
      var layout = AlignmentProfileHelpers.CurrentLayout(profile);
      var editedIndex = layout.FindIndex(p => p.Station == pvi.RawStation);
      var edited = layout[editedIndex];
      layout[editedIndex] = edited with
      {
        Station = newStation ?? edited.Station,
        Elevation = elevation ?? edited.Elevation,
        CurveLength = k.HasValue ? null : curveLength ?? edited.CurveLength,
        K = k,
      };

      if (newStation.HasValue)
      {
        AlignmentProfileHelpers.EnsureStationOnAlignment(newStation.Value, alignment);
        var pvis = profile.PVIs.Cast<ProfilePVI>().ToList();
        var index = pvis.FindIndex(p => p.RawStation == pvi.RawStation);
        var prev = index > 0 ? pvis[index - 1].RawStation : double.NegativeInfinity;
        var next = index < pvis.Count - 1 ? pvis[index + 1].RawStation : double.PositiveInfinity;
        if (newStation.Value <= prev + 1e-6 || newStation.Value >= next - 1e-6)
        {
          throw new JsonRpcDispatchException(
            "CIVIL3D.INVALID_INPUT",
            $"newStation {newStation.Value:0.###} must stay between the neighbouring PVIs ({prev:0.###} and {next:0.###}).");
        }
      }
      AlignmentProfileHelpers.EnsureCurvesFit(layout, profile.Name);
      try
      {
        if (newStation.HasValue)
          pvi.RawStation = newStation.Value;
        if (elevation.HasValue)
          pvi.Elevation = elevation.Value;
      }
      catch (Autodesk.AutoCAD.Runtime.Exception exception)
      {
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Civil 3D rejected moving PVI {pvi.RawStation:0.###}: {exception.Message}. The transaction was not committed.");
      }

      if (curveLength.HasValue || k.HasValue)
      {
        var curve = pvi.VerticalCurve;
        if (!AlignmentProfileHelpers.IsVerticalCurve(curve))
        {
          throw new JsonRpcDispatchException(
            "CIVIL3D.INVALID_INPUT",
            $"PVI {pvi.RawStation:0.###} has no vertical curve; use add_curve first.");
        }
        try
        {
          if (curveLength.HasValue)
            curve!.Length = curveLength.Value;
          else if (curve is ProfileParabolaSymmetric sym)
            sym.K = k!.Value;
          else if (curve is ProfileParabolaAsymmetric asym)
            asym.K = k!.Value;
          else if (curve is ProfileCircular circ)
            circ.K = k!.Value;
        }
        catch (Autodesk.AutoCAD.Runtime.Exception exception)
        {
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Civil 3D rejected the curve change at PVI {pvi.RawStation:0.###}: {exception.Message}");
        }
      }

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["profileName"] = profile.Name,
        ["before"] = before,
        ["pvis"] = AlignmentProfileHelpers.DescribePvis(profile),
        ["success"] = true,
      };
    });
  }

  private static double ReadTolerance(JsonObject? parameters)
  {
    var tolerance = PluginRuntime.GetOptionalDouble(parameters, "tolerance") ?? AlignmentProfileHelpers.DefaultPviTolerance;
    if (!(tolerance >= 0))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "tolerance must be 0 or greater.");
    return tolerance;
  }

  private static void EnsureInteriorPvi(Profile profile, ProfilePVI pvi)
  {
    var pvis = profile.PVIs.Cast<ProfilePVI>().ToList();
    var index = pvis.FindIndex(p => p.RawStation == pvi.RawStation);
    if (index <= 0 || index >= pvis.Count - 1)
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"PVI {pvi.RawStation:0.###} is the first or last PVI of '{profile.Name}'; a vertical curve needs a tangent on each side.");
    }
  }

  private static void EnsureCurveFits(Profile profile, ProfilePVI pvi, double length)
  {
    var pvis = profile.PVIs.Cast<ProfilePVI>().ToList();
    var index = pvis.FindIndex(p => p.RawStation == pvi.RawStation);
    double HalfCurve(ProfilePVI other) =>
      AlignmentProfileHelpers.IsVerticalCurve(other.VerticalCurve) ? other.VerticalCurve!.Length / 2 : 0;
    var prev = pvis[index - 1];
    var next = pvis[index + 1];
    var roomBack = pvi.RawStation - prev.RawStation - HalfCurve(prev);
    var roomAhead = next.RawStation - pvi.RawStation - HalfCurve(next);
    if (length / 2 > roomBack + 1e-6 || length / 2 > roomAhead + 1e-6)
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"A {length:0.###} curve at PVI {pvi.RawStation:0.###} does not fit: room is {roomBack:0.###} behind and {roomAhead:0.###} ahead (half-length {length / 2:0.###}). Max length here: {2 * Math.Min(roomBack, roomAhead):0.###}.");
    }
  }

  // ─── profileSetGrade ──────────────────────────────────────────────────────

  public static Task<object?> SetGradeAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");
    var entityIndex = (int)(PluginRuntime.GetRequiredDouble(parameters, "entityIndex"));
    var grade = PluginRuntime.GetRequiredDouble(parameters, "grade");

    throw new JsonRpcDispatchException(
      "CIVIL3D.API_ERROR",
      $"Cannot set grade {grade} on profile entity {entityIndex} in '{profileName}': ProfileTangent.Grade is read-only in the Civil 3D 2026 .NET API. " +
      "Edit the adjoining PVIs instead.");
  }

  // ─── profileGetElevation ──────────────────────────────────────────────────

  /// <summary>
  /// Delegates to the same underlying implementation as
  /// ProfileCommands.GetProfileElevationAsync but is exposed as a
  /// dedicated tool per JFS-10 requirements.
  /// </summary>
  public static Task<object?> GetElevationAsync(JsonObject? parameters)
  {
    return ProfileCommands.GetProfileElevationAsync(parameters);
  }

  // ─── profileCheckKValues ──────────────────────────────────────────────────

  public static Task<object?> CheckKValuesAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");
    var designSpeed = PluginRuntime.GetOptionalDouble(parameters, "designSpeed");
    var kCrestOverride = PluginRuntime.GetOptionalDouble(parameters, "kCrestMin");
    var kSagOverride = PluginRuntime.GetOptionalDouble(parameters, "kSagMin");
    if (!designSpeed.HasValue && !(kCrestOverride.HasValue && kSagOverride.HasValue))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Pass designSpeed, or both kCrestMin and kSagMin.");

    double kCrestMin;
    double kSagMin;
    if (designSpeed.HasValue)
    {
      (kSagMin, kCrestMin) = LookupKValues(BuildDefaultKTable(), designSpeed.Value);
    }
    else
    {
      kSagMin = 0;
      kCrestMin = 0;
    }
    kCrestMin = kCrestOverride ?? kCrestMin;
    kSagMin = kSagOverride ?? kSagMin;
    var source = kCrestOverride.HasValue && kSagOverride.HasValue
      ? "parameters"
      : kCrestOverride.HasValue || kSagOverride.HasValue ? "parameters+default_table" : "default_table";

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var profile = CivilObjectUtils.FindProfileByName(alignment, transaction, profileName, OpenMode.ForRead);

      var results = new List<Dictionary<string, object?>>();
      var index = 0;
      foreach (ProfileEntity entity in profile.Entities)
      {
        var grades = AlignmentProfileHelpers.CurveGrades(entity);
        if (grades == null)
        {
          index++;
          continue;
        }

        var (gradeIn, gradeOut, isSag) = grades.Value;
        var curveLength = entity.Length;
        var aPercent = Math.Abs(gradeOut - gradeIn) * 100.0;
        var kValue = AlignmentProfileHelpers.KFromCurve(curveLength, gradeIn, gradeOut);
        var requiredK = isSag ? kSagMin : kCrestMin;
        var passes = !kValue.HasValue || kValue.Value >= requiredK - 1e-9;

        results.Add(new Dictionary<string, object?>
        {
          ["entityIndex"] = index,
          ["startStation"] = Math.Round(entity.StartStation, 3),
          ["endStation"] = Math.Round(entity.EndStation, 3),
          ["curveType"] = isSag ? "sag" : "crest",
          ["curveLength"] = Math.Round(curveLength, 3),
          ["gradeInPercent"] = Math.Round(gradeIn * 100.0, 4),
          ["gradeOutPercent"] = Math.Round(gradeOut * 100.0, 4),
          ["algebraicDifferencePercent"] = Math.Round(aPercent, 4),
          ["kValue"] = kValue.HasValue ? Math.Round(kValue.Value, 2) : null,
          ["requiredK"] = requiredK,
          ["minimumLength"] = Math.Round(requiredK * aPercent, 2),
          ["passes"] = passes,
        });
        index++;
      }

      var failing = results.Count(r => !(bool)(r["passes"] ?? false));
      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["profileName"] = profile.Name,
        ["designSpeed"] = designSpeed,
        ["kSagMinimum"] = kSagMin,
        ["kCrestMinimum"] = kCrestMin,
        ["kSource"] = source,
        ["defaultTable"] = DefaultKTableName,
        ["kDefinition"] = "K = L / A, L in drawing units, A = |gradeOut - gradeIn| in percent",
        ["curves"] = results,
        ["allPass"] = failing == 0,
        ["summary"] = failing == 0
          ? $"All {results.Count} vertical curve(s) meet K crest >= {kCrestMin}, K sag >= {kSagMin}."
          : $"{failing} of {results.Count} curve(s) are below K crest >= {kCrestMin} / K sag >= {kSagMin}.",
      };
    });
  }

  // ─── profileViewCreate ────────────────────────────────────────────────────

  // Gap between the drawing and an automatically placed profile view (drawing units).
  private const double AutoPlacementMargin = 20.0;

  public static Task<object?> ProfileViewCreateAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileViewName = PluginRuntime.GetRequiredString(parameters, "profileViewName");
    var insertX = PluginRuntime.GetOptionalDouble(parameters, "insertX");
    var insertY = PluginRuntime.GetOptionalDouble(parameters, "insertY");
    if (insertX.HasValue != insertY.HasValue)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Pass both insertX and insertY, or neither for automatic placement.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var autoPlace = !insertX.HasValue;
      // Measured before creating the view so it is not part of the "existing drawing".
      var drawingExtents = autoPlace ? GetModelSpaceExtents(database, transaction, null) : null;
      var insertionPoint = autoPlace ? Point3d.Origin : new Point3d(insertX!.Value, insertY!.Value, 0);

      var styleId = LookupUtils.GetProfileViewStyleId(
        civilDoc, transaction, PluginRuntime.GetOptionalString(parameters, "style"));
      var bandSetId = LookupUtils.GetProfileViewBandSetId(
        civilDoc, transaction, PluginRuntime.GetOptionalString(parameters, "bandSet"));
      var bandProfiles = ResolveBandProfiles(alignment, transaction, parameters);

      // Civil 3D 2026 signatures (verified in AeccDbMgd metadata): Create(alignmentId, insertPosition)
      // and Create(alignmentId, insertPosition, name, bandSetId, styleId). The old reflection probes
      // used argument orders that do not exist, so view_create always failed.
      ObjectId pvId;
      if (!styleId.IsNull && !bandSetId.IsNull)
      {
        pvId = ProfileView.Create(alignment.ObjectId, insertionPoint, profileViewName, bandSetId, styleId);
      }
      else
      {
        pvId = ProfileView.Create(alignment.ObjectId, insertionPoint);
        var created = CivilObjectUtils.GetRequiredObject<ProfileView>(transaction, pvId, OpenMode.ForWrite);
        created.Name = profileViewName;
        if (!styleId.IsNull)
          created.StyleId = styleId;
        if (!bandSetId.IsNull)
          created.Bands.ImportBandSetStyle(bandSetId);
      }

      if (pvId.IsNull)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.TRANSACTION_FAILED",
          "ProfileView.Create returned a null id.");
      }

      var profileView = CivilObjectUtils.GetRequiredObject<ProfileView>(transaction, pvId, OpenMode.ForWrite);
      ApplyRanges(profileView, parameters);
      var bandsUpdated = ApplyBandProfiles(profileView, bandProfiles);
      if (autoPlace)
        MoveViewTo(profileView, AutoPlacementTarget(drawingExtents), database, transaction);

      var result = DescribePlacement(profileView, database, transaction);
      result["profileViewName"] = profileView.Name;
      result["handle"] = CivilObjectUtils.GetHandle(profileView);
      result["alignmentName"] = alignment.Name;
      result["stationRange"] = new Dictionary<string, object?> { ["start"] = profileView.StationStart, ["end"] = profileView.StationEnd };
      result["elevationRange"] = new Dictionary<string, object?> { ["min"] = profileView.ElevationMin, ["max"] = profileView.ElevationMax };
      result["bandsUpdated"] = bandsUpdated;
      result["placement"] = autoPlace ? "auto" : "manual";
      result["success"] = true;
      return result;
    });
  }

  // ─── profileViewMove ──────────────────────────────────────────────────────

  public static Task<object?> ProfileViewMoveAsync(JsonObject? parameters)
  {
    var profileViewName = PluginRuntime.GetRequiredString(parameters, "profileViewName");
    var insertX = PluginRuntime.GetOptionalDouble(parameters, "insertX");
    var insertY = PluginRuntime.GetOptionalDouble(parameters, "insertY");
    if (insertX.HasValue != insertY.HasValue)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Pass both insertX and insertY, or neither for automatic placement.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var found = FindProfileViewByName(civilDoc, transaction, profileViewName);
      var profileView = CivilObjectUtils.GetRequiredObject<ProfileView>(transaction, found.ObjectId, OpenMode.ForWrite);
      var autoPlace = !insertX.HasValue;
      // insertX/insertY are the lower-left corner of the whole view (grid + bands + labels).
      var target = autoPlace
        ? AutoPlacementTarget(GetModelSpaceExtents(database, transaction, profileView))
        : new Point3d(insertX!.Value, insertY!.Value, 0);
      MoveViewTo(profileView, target, database, transaction);

      var result = DescribePlacement(profileView, database, transaction);
      result["profileViewName"] = profileView.Name;
      result["placement"] = autoPlace ? "auto" : "manual";
      result["moved"] = true;
      return result;
    });
  }

  private static Extents3d? GetModelSpaceExtents(Database database, Transaction transaction, ProfileView? exclude)
  {
    Extents3d? total = null;
    foreach (var (_, extents) in EnumerateModelSpaceExtents(database, transaction, exclude))
    {
      if (total.HasValue)
      {
        var merged = total.Value;
        merged.AddExtents(extents);
        total = merged;
      }
      else
      {
        total = extents;
      }
    }
    return total;
  }

  // Excludes the given view and what belongs to it: its band label groups (separate entities that
  // span the view's width) and Profile entities, which are drawn inside profile views.
  private static IEnumerable<(AcEntity Entity, Extents3d Extents)> EnumerateModelSpaceExtents(
    Database database, Transaction transaction, ProfileView? exclude)
  {
    var blockTable = CivilObjectUtils.GetRequiredObject<BlockTable>(transaction, database.BlockTableId, OpenMode.ForRead);
    var modelSpace = CivilObjectUtils.GetRequiredObject<BlockTableRecord>(
      transaction, blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);
    foreach (ObjectId id in modelSpace)
    {
      if (exclude != null && id == exclude.ObjectId) continue;
      if (transaction.GetObject(id, OpenMode.ForRead) is not AcEntity entity) continue;
      if (exclude != null && entity is Profile) continue;
      if (exclude != null && IsBandOf(entity, exclude.ObjectId)) continue;
      if (!TryGetReliableExtents(entity, out var extents)) continue;
      yield return (entity, extents);
    }
  }

  // A Site has no geometry of its own and an empty label group (e.g. a superelevation band with no
  // data) has nothing drawn; both report placeholder extents at (0; 0) that threw the placement off.
  private static bool TryGetReliableExtents(AcEntity entity, out Extents3d extents)
  {
    extents = default;
    if (entity is Site || entity is LabelGroup { SubEntityCount: 0 })
    {
      PluginLog.Info("ProfileView", $"ignored extents of {entity.GetType().Name} {entity.Handle} (no geometry)");
      return false;
    }
    try
    {
      extents = entity.GeometricExtents;
      return true;
    }
    catch (Autodesk.AutoCAD.Runtime.Exception)
    {
      return false; // entities without geometry (empty surfaces, etc.)
    }
  }

  private static string FormatExtents(Extents3d extents) =>
    $"({extents.MinPoint.X:F3}; {extents.MinPoint.Y:F3})-({extents.MaxPoint.X:F3}; {extents.MaxPoint.Y:F3})";

  private static Point3d AutoPlacementTarget(Extents3d? drawingExtents)
  {
    PluginLog.Info("ProfileView",
      $"auto placement: drawing extents={(drawingExtents.HasValue ? FormatExtents(drawingExtents.Value) : "none")}");
    return drawingExtents.HasValue
      ? new Point3d(drawingExtents.Value.MaxPoint.X + AutoPlacementMargin, drawingExtents.Value.MinPoint.Y, 0)
      : Point3d.Origin;
  }

  // Bands with a title block stick out of the grid, so matching by width missed them.
  private static bool IsBandOf(AcEntity entity, ObjectId viewId) =>
    entity is ProfileBandLabelGroup band && band.ViewId == viewId;

  // Grid + bands: GeometricExtents of a ProfileView covers only the grid.
  private static Extents3d GetViewTotalExtents(ProfileView view, Database database, Transaction transaction)
  {
    var viewExtents = view.GeometricExtents;
    var total = viewExtents;
    var blockTable = CivilObjectUtils.GetRequiredObject<BlockTable>(transaction, database.BlockTableId, OpenMode.ForRead);
    var modelSpace = CivilObjectUtils.GetRequiredObject<BlockTableRecord>(
      transaction, blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);
    foreach (ObjectId id in modelSpace)
    {
      if (transaction.GetObject(id, OpenMode.ForRead) is not AcEntity entity) continue;
      if (!IsBandOf(entity, view.ObjectId)) continue;
      if (!TryGetReliableExtents(entity, out var extents)) continue;
      PluginLog.Info("ProfileView",
        $"[{view.Name}] band {entity.GetType().Name} {entity.Handle} {FormatExtents(extents)} subEntities={((LabelGroup)entity).SubEntityCount}");
      total.AddExtents(extents);
    }
    return total;
  }

  // TransformBy is a no-op on profile views; they move through Graph.Location (bands follow).
  private static void MoveViewTo(ProfileView view, Point3d target, Database database, Transaction transaction)
  {
    var total = GetViewTotalExtents(view, database, transaction);
    var totalMin = total.MinPoint;
    var location = view.Location;
    PluginLog.Info("ProfileView",
      $"[{view.Name}] grid={FormatExtents(view.GeometricExtents)} total={FormatExtents(total)} location={location} target={target}");
    view.Location = new Point3d(location.X + target.X - totalMin.X, location.Y + target.Y - totalMin.Y, location.Z);
  }

  private static Dictionary<string, object?> DescribePlacement(ProfileView view, Database database, Transaction transaction)
  {
    var extents = GetViewTotalExtents(view, database, transaction);
    var overlapping = EnumerateModelSpaceExtents(database, transaction, view)
      .Where(item => item.Extents.MinPoint.X < extents.MaxPoint.X && item.Extents.MaxPoint.X > extents.MinPoint.X
        && item.Extents.MinPoint.Y < extents.MaxPoint.Y && item.Extents.MaxPoint.Y > extents.MinPoint.Y)
      .Select(item => item.Entity.GetType().Name)
      .ToList();
    return new Dictionary<string, object?>
    {
      ["extents"] = new Dictionary<string, object?>
      {
        ["minX"] = Math.Round(extents.MinPoint.X, 3),
        ["minY"] = Math.Round(extents.MinPoint.Y, 3),
        ["maxX"] = Math.Round(extents.MaxPoint.X, 3),
        ["maxY"] = Math.Round(extents.MaxPoint.Y, 3),
      },
      ["overlapsExisting"] = overlapping.Count > 0,
      ["overlappingCount"] = overlapping.Count,
      ["overlappingTypes"] = overlapping.Distinct().Take(10).ToList(),
    };
  }

  // ─── profileViewBandSet ───────────────────────────────────────────────────

  public static Task<object?> ProfileViewBandSetAsync(JsonObject? parameters)
  {
    var profileViewName = PluginRuntime.GetRequiredString(parameters, "profileViewName");
    var bandSetName = PluginRuntime.GetOptionalString(parameters, "bandSetName");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var profileView = FindProfileViewByName(civilDoc, transaction, profileViewName);
      var writeView = CivilObjectUtils.GetRequiredObject<ProfileView>(
        transaction, profileView.ObjectId, OpenMode.ForWrite);
      var alignment = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, writeView.AlignmentId, OpenMode.ForRead);
      var bandProfiles = ResolveBandProfiles(alignment, transaction, parameters);
      if (string.IsNullOrWhiteSpace(bandSetName) && bandProfiles == null)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Pass bandSetName, bandProfiles, or both.");

      if (!string.IsNullOrWhiteSpace(bandSetName))
      {
        var bandSetId = LookupUtils.GetProfileViewBandSetId(civilDoc, transaction, bandSetName);
        writeView.Bands.ImportBandSetStyle(bandSetId);
      }
      var bandsUpdated = ApplyBandProfiles(writeView, bandProfiles);

      return new Dictionary<string, object?>
      {
        ["profileViewName"] = profileView.Name,
        ["bandSetName"] = bandSetName,
        ["bandsUpdated"] = bandsUpdated,
        ["bands"] = DescribeBands(writeView, transaction),
        ["success"] = true,
      };
    });
  }

  // ─── profileViewList / profileViewDelete ──────────────────────────────────

  public static Task<object?> ProfileViewListAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetOptionalString(parameters, "alignmentName");
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var views = new List<Dictionary<string, object?>>();
      foreach (var view in EnumerateProfileViews(database, transaction))
      {
        if (!string.IsNullOrWhiteSpace(alignmentName)
          && !string.Equals(view.AlignmentName, alignmentName, StringComparison.OrdinalIgnoreCase))
          continue;
        views.Add(new Dictionary<string, object?>
        {
          ["name"] = view.Name,
          ["handle"] = CivilObjectUtils.GetHandle(view),
          ["alignmentName"] = view.AlignmentName,
          ["stationStart"] = Math.Round(view.StationStart, 3),
          ["stationEnd"] = Math.Round(view.StationEnd, 3),
          ["elevationMin"] = Math.Round(view.ElevationMin, 3),
          ["elevationMax"] = Math.Round(view.ElevationMax, 3),
          ["stationRangeMode"] = view.StationRangeMode.ToString(),
          ["elevationRangeMode"] = view.ElevationRangeMode.ToString(),
          ["location"] = new Dictionary<string, object?> { ["x"] = Math.Round(view.Location.X, 3), ["y"] = Math.Round(view.Location.Y, 3) },
          ["bands"] = DescribeBands(view, transaction),
        });
      }
      return new Dictionary<string, object?> { ["profileViews"] = views, ["count"] = views.Count };
    });
  }

  public static Task<object?> ProfileViewDeleteAsync(JsonObject? parameters)
  {
    var profileViewName = PluginRuntime.GetRequiredString(parameters, "profileViewName");
    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var found = FindProfileViewByName(civilDoc, transaction, profileViewName);
      var view = CivilObjectUtils.GetRequiredObject<ProfileView>(transaction, found.ObjectId, OpenMode.ForWrite);
      var name = view.Name;
      view.Erase();
      return new Dictionary<string, object?> { ["profileViewName"] = name, ["deleted"] = true };
    });
  }

  private static IEnumerable<ProfileView> EnumerateProfileViews(Database database, Transaction transaction)
  {
    var blockTable = CivilObjectUtils.GetRequiredObject<BlockTable>(transaction, database.BlockTableId, OpenMode.ForRead);
    var modelSpace = CivilObjectUtils.GetRequiredObject<BlockTableRecord>(
      transaction, blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);
    foreach (ObjectId id in modelSpace)
    {
      if (transaction.GetObject(id, OpenMode.ForRead) is ProfileView view)
        yield return view;
    }
  }

  // ─── Ranges and band profiles ─────────────────────────────────────────────

  private static void ApplyRanges(ProfileView view, JsonObject? parameters)
  {
    var stationStart = PluginRuntime.GetOptionalDouble(parameters, "stationStart");
    var stationEnd = PluginRuntime.GetOptionalDouble(parameters, "stationEnd");
    var elevationMin = PluginRuntime.GetOptionalDouble(parameters, "elevationMin");
    var elevationMax = PluginRuntime.GetOptionalDouble(parameters, "elevationMax");
    try
    {
      if (stationStart.HasValue || stationEnd.HasValue)
      {
        var start = stationStart ?? view.StationStart;
        var end = stationEnd ?? view.StationEnd;
        if (end <= start)
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"stationEnd ({end}) must be greater than stationStart ({start}).");
        view.StationRangeMode = StationRangeType.UserSpecified;
        // Setting start past the current end (or the reverse) is rejected, so widen first.
        if (start >= view.StationEnd)
        {
          view.StationEnd = end;
          view.StationStart = start;
        }
        else
        {
          view.StationStart = start;
          view.StationEnd = end;
        }
      }
      if (elevationMin.HasValue || elevationMax.HasValue)
      {
        var min = elevationMin ?? view.ElevationMin;
        var max = elevationMax ?? view.ElevationMax;
        if (max <= min)
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"elevationMax ({max}) must be greater than elevationMin ({min}).");
        view.ElevationRangeMode = ElevationRangeType.UserSpecified;
        if (min >= view.ElevationMax)
        {
          view.ElevationMax = max;
          view.ElevationMin = min;
        }
        else
        {
          view.ElevationMin = min;
          view.ElevationMax = max;
        }
      }
    }
    catch (Autodesk.AutoCAD.Runtime.Exception exception)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Civil 3D rejected the view range: {exception.Message}");
    }
  }

  private sealed record BandProfiles(ObjectId Profile1Id, ObjectId Profile2Id);

  private static BandProfiles? ResolveBandProfiles(Alignment alignment, Transaction transaction, JsonObject? parameters)
  {
    if (PluginRuntime.GetParameter(parameters, "bandProfiles") is not JsonObject node)
      return null;
    var profile1 = PluginRuntime.GetOptionalString(node, "profile1");
    var profile2 = PluginRuntime.GetOptionalString(node, "profile2");
    if (string.IsNullOrWhiteSpace(profile1) && string.IsNullOrWhiteSpace(profile2))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "bandProfiles needs profile1 and/or profile2 (profile names on the view's alignment).");
    ObjectId Resolve(string? name) => string.IsNullOrWhiteSpace(name)
      ? ObjectId.Null
      : CivilObjectUtils.FindProfileByName(alignment, transaction, name, OpenMode.ForRead).ObjectId;
    return new BandProfiles(Resolve(profile1), Resolve(profile2));
  }

  // Profile data bands compare profile1 (usually existing ground) with profile2 (design) for
  // the cut/fill rows of the guitar; vertical geometry bands only use profile1.
  private static int ApplyBandProfiles(ProfileView view, BandProfiles? profiles)
  {
    if (profiles == null)
      return 0;
    var updated = 0;
    var top = view.Bands.GetTopBandItems();
    updated += ApplyBandProfiles(top, profiles);
    view.Bands.SetTopBandItems(top);
    var bottom = view.Bands.GetBottomBandItems();
    updated += ApplyBandProfiles(bottom, profiles);
    view.Bands.SetBottomBandItems(bottom);
    return updated;
  }

  private static int ApplyBandProfiles(ProfileViewBandItemCollection items, BandProfiles profiles)
  {
    var updated = 0;
    foreach (ProfileViewBandItem item in items)
    {
      if (item.BandType == Autodesk.Civil.BandType.ProfileData)
      {
        var assigned = false;
        if (!profiles.Profile1Id.IsNull)
        {
          item.Profile1Id = profiles.Profile1Id;
          assigned = true;
        }
        if (!profiles.Profile2Id.IsNull)
        {
          item.Profile2Id = profiles.Profile2Id;
          assigned = true;
        }
        if (assigned) updated++;
      }
      else if (item.BandType == Autodesk.Civil.BandType.VerticalGeometry)
      {
        var id = !profiles.Profile2Id.IsNull ? profiles.Profile2Id : profiles.Profile1Id;
        if (id.IsNull) continue;
        item.Profile1Id = id;
        updated++;
      }
    }
    return updated;
  }

  private static List<Dictionary<string, object?>> DescribeBands(ProfileView view, Transaction transaction)
  {
    var result = new List<Dictionary<string, object?>>();
    string? ProfileName(ObjectId id) =>
      id.IsNull ? null : CivilObjectUtils.GetName(transaction.GetObject(id, OpenMode.ForRead));
    void Add(ProfileViewBandItemCollection items, string location)
    {
      foreach (ProfileViewBandItem item in items)
      {
        result.Add(new Dictionary<string, object?>
        {
          ["location"] = location,
          ["bandType"] = item.BandType.ToString(),
          ["style"] = item.BandStyleId.IsNull ? null : CivilObjectUtils.GetName(transaction.GetObject(item.BandStyleId, OpenMode.ForRead)),
          ["profile1"] = ProfileName(item.Profile1Id),
          ["profile2"] = ProfileName(item.Profile2Id),
        });
      }
    }
    Add(view.Bands.GetTopBandItems(), "top");
    Add(view.Bands.GetBottomBandItems(), "bottom");
    return result;
  }

  // ─── Private helpers ─────────────────────────────────────────────────────

  internal static ProfileView FindProfileViewByName(
    Autodesk.Civil.ApplicationServices.CivilDocument civilDoc,
    Transaction transaction,
    string name)
  {
    // Profile views live in model space; enumerate all ProfileView objects
    var database = CivilObjectUtils.GetDatabase(civilDoc);
    var blockTable = CivilObjectUtils.GetRequiredObject<BlockTable>(
      transaction, database.BlockTableId, OpenMode.ForRead);
    var modelSpace = CivilObjectUtils.GetRequiredObject<BlockTableRecord>(
      transaction, blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);

    foreach (ObjectId objectId in modelSpace)
    {
      var obj = transaction.GetObject(objectId, OpenMode.ForRead);
      if (obj is ProfileView pv
        && string.Equals(pv.Name, name, StringComparison.OrdinalIgnoreCase))
      {
        return pv;
      }
    }

    throw new JsonRpcDispatchException(
      "CIVIL3D.OBJECT_NOT_FOUND",
      $"Profile view '{name}' was not found in model space.");
  }

  private const string DefaultKTableName =
    "AASHTO 2011 metric, stopping sight distance (Tables 3-34/3-36). Not DNV: to be checked with Joaco; pass kCrestMin/kSagMin for DNV values.";

  // (speed km/h, K sag, K crest). Design K values from the AASHTO Green Book 2011 metric tables.
  private static List<(double speed, double kSag, double kCrest)> BuildDefaultKTable() =>
  [
    (20, 3, 1),
    (30, 6, 2),
    (40, 9, 4),
    (50, 13, 7),
    (60, 18, 11),
    (70, 23, 17),
    (80, 30, 26),
    (90, 38, 39),
    (100, 45, 52),
    (110, 55, 74),
    (120, 63, 95),
    (130, 73, 124),
  ];

  private static (double kSag, double kCrest) LookupKValues(
    List<(double speed, double kSag, double kCrest)> table,
    double designSpeed)
  {
    // Find exact match first
    var exact = table.FirstOrDefault(t => Math.Abs(t.speed - designSpeed) < 0.5);
    if (exact != default)
    {
      return (exact.kSag, exact.kCrest);
    }

    // Interpolate between nearest values
    var lower = table.LastOrDefault(t => t.speed <= designSpeed);
    var upper = table.FirstOrDefault(t => t.speed > designSpeed);

    if (lower == default)
    {
      return (table[0].kSag, table[0].kCrest);
    }

    if (upper == default)
    {
      return (table[^1].kSag, table[^1].kCrest);
    }

    var ratio = (designSpeed - lower.speed) / (upper.speed - lower.speed);
    return (
      lower.kSag + ratio * (upper.kSag - lower.kSag),
      lower.kCrest + ratio * (upper.kCrest - lower.kCrest));
  }
}
