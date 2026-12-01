using System.Text.Json.Nodes;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil.DatabaseServices;
using AcDbObject = Autodesk.AutoCAD.DatabaseServices.DBObject;
using AcDbEntity = Autodesk.AutoCAD.DatabaseServices.Entity;
using CivilAssembly = Autodesk.Civil.DatabaseServices.Assembly;
using CivilSurface = Autodesk.Civil.DatabaseServices.Surface;
using CivilFeatureLine = Autodesk.Civil.DatabaseServices.FeatureLine;

namespace Civil3DMcpPlugin;

/// <summary>
/// Handlers for civil3d_corridor editing actions: target mappings, regions, baselines,
/// corridor surfaces, styles and feature line export.
/// </summary>
public static class CorridorEditingCommands
{
  private const double StationTolerance = 1e-6;

  // -------------------------------------------------------------------------
  // getCorridorTargetMappings
  // -------------------------------------------------------------------------

  public static Task<object?> GetCorridorTargetMappingsAsync(JsonObject? parameters)
  {
    var corridorName = PluginRuntime.GetRequiredString(parameters, "corridorName");
    var regionIndex = PluginRuntime.GetOptionalInt(parameters, "regionIndex");
    var baselineIndex = PluginRuntime.GetOptionalInt(parameters, "baselineIndex") ?? 0;

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var corridor = CivilObjectUtils.FindCorridorByName(civilDoc, transaction, corridorName, OpenMode.ForRead);
      var baseline = GetBaseline(corridor, baselineIndex);
      var regions = baseline.BaselineRegions;
      if (regionIndex.HasValue)
        ValidateRegionIndex(corridorName, baselineIndex, regions.Count, regionIndex.Value);

      var results = new List<Dictionary<string, object?>>();
      for (var ri = 0; ri < regions.Count; ri++)
      {
        if (regionIndex.HasValue && ri != regionIndex.Value) continue;
        var region = regions[ri];
        results.Add(new Dictionary<string, object?>
        {
          ["regionIndex"] = ri,
          ["regionName"] = region.Name,
          ["startStation"] = region.StartStation,
          ["endStation"] = region.EndStation,
          ["targets"] = ReadTargetMappings(region, transaction),
        });
      }

      return new Dictionary<string, object?>
      {
        ["corridorName"] = corridorName,
        ["baselineIndex"] = baselineIndex,
        ["regions"] = results,
      };
    });
  }

  // -------------------------------------------------------------------------
  // setCorridorTargetMappings
  // -------------------------------------------------------------------------

  private sealed record TargetRequest(string ParameterName, string TargetKind, string CompatibilityKind, ObjectId TargetId, string? SubassemblyFilter, string Label);

  public static Task<object?> SetCorridorTargetMappingsAsync(JsonObject? parameters)
  {
    var corridorName = PluginRuntime.GetRequiredString(parameters, "corridorName");
    var allRegions = PluginRuntime.GetOptionalBool(parameters, "allRegions") ?? false;
    var regionIndex = PluginRuntime.GetOptionalInt(parameters, "regionIndex") ?? 0;
    var baselineIndex = PluginRuntime.GetOptionalInt(parameters, "baselineIndex") ?? 0;
    var rebuild = PluginRuntime.GetOptionalBool(parameters, "rebuild") ?? true;
    var targetsNode = PluginRuntime.GetParameter(parameters, "targets") as JsonArray
      ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "targets array is required.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var corridor = CivilObjectUtils.FindCorridorByName(civilDoc, transaction, corridorName, OpenMode.ForWrite);
      var baseline = GetBaseline(corridor, baselineIndex);
      var regionCount = baseline.BaselineRegions.Count;
      if (!allRegions)
        ValidateRegionIndex(corridorName, baselineIndex, regionCount, regionIndex);
      var regionIndexes = allRegions ? Enumerable.Range(0, regionCount).ToList() : new List<int> { regionIndex };

      var requests = new List<TargetRequest>();
      foreach (var targetNode in targetsNode)
      {
        if (targetNode is not JsonObject t) continue;
        var paramName = t["parameterName"]?.GetValue<string>();
        var targetType = t["targetType"]?.GetValue<string>();
        var targetName = t["targetName"]?.GetValue<string>();
        var targetHandle = t["targetHandle"]?.GetValue<string>();
        var alignmentName = t["alignmentName"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(paramName) || string.IsNullOrWhiteSpace(targetType)
          || (string.IsNullOrWhiteSpace(targetName) && string.IsNullOrWhiteSpace(targetHandle)))
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
            "Each target needs parameterName, targetType and targetName (or targetHandle).");

        var kind = targetType!.Trim().ToLowerInvariant().Replace("_", "").Replace(" ", "");
        var targetId = ResolveTargetObjectId(civilDoc, database, transaction, kind, targetName, targetHandle, alignmentName);
        var label = targetName ?? targetHandle!;
        var compatibilityKind = kind == "polyline" && transaction.GetObject(targetId, OpenMode.ForRead) is Polyline3d ? "polyline3d" : kind;
        requests.Add(new TargetRequest(paramName!, kind, compatibilityKind, targetId, t["subassemblyName"]?.GetValue<string>(), label));
      }

      var matchedPerRequest = new int[requests.Count];
      var regionsChanged = new List<int>();
      foreach (var ri in regionIndexes)
      {
        var region = baseline.BaselineRegions[ri];
        var regionTargets = region.GetTargets();
        var changed = false;
        for (var i = 0; i < requests.Count; i++)
        {
          var matched = ApplyTargetMapping(regionTargets, requests[i]);
          matchedPerRequest[i] += matched;
          changed |= matched > 0;
        }
        if (!changed) continue;
        region.SetTargets(regionTargets);
        regionsChanged.Add(ri);
      }

      for (var i = 0; i < requests.Count; i++)
      {
        if (matchedPerRequest[i] > 0) continue;
        var request = requests[i];
        var available = regionIndexes.Count == 0
          ? new List<string>()
          : DescribeTargets(baseline.BaselineRegions[regionIndexes[0]].GetTargets()).ToList();
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
          $"No target named '{request.ParameterName}'{(string.IsNullOrWhiteSpace(request.SubassemblyFilter) ? "" : $" for subassembly '{request.SubassemblyFilter}'")} in {(allRegions ? "any region" : $"region {regionIndex}")}. {ResponseShapes.FormatAvailable(available)}");
      }

      if (rebuild) RebuildCorridorAndSurfaces(corridor, transaction);

      var appliedCount = matchedPerRequest.Sum();
      return new Dictionary<string, object?>
      {
        ["corridorName"] = corridorName,
        ["baselineIndex"] = baselineIndex,
        ["regionIndex"] = allRegions ? null : regionIndex,
        ["regionsChanged"] = regionsChanged,
        ["targetsApplied"] = appliedCount,
        ["rebuilt"] = rebuild,
        ["state"] = CorridorState(corridor),
        ["message"] = rebuild
          ? $"Applied {appliedCount} target mapping(s) and rebuilt corridor '{corridorName}'."
          : $"Applied {appliedCount} target mapping(s); corridor '{corridorName}' not rebuilt (call rebuild).",
      };
    });
  }

  // -------------------------------------------------------------------------
  // addCorridorRegion
  // -------------------------------------------------------------------------

  public static Task<object?> AddCorridorRegionAsync(JsonObject? parameters)
  {
    var corridorName = PluginRuntime.GetRequiredString(parameters, "corridorName");
    var baselineIndex = PluginRuntime.GetOptionalInt(parameters, "baselineIndex") ?? 0;
    var assemblyName = PluginRuntime.GetRequiredString(parameters, "assemblyName");
    var startStation = PluginRuntime.GetRequiredDouble(parameters, "startStation");
    var endStation = PluginRuntime.GetRequiredDouble(parameters, "endStation");
    var frequency = PluginRuntime.GetOptionalDouble(parameters, "frequency") ?? 10.0;
    var frequencyAtCurves = PluginRuntime.GetOptionalDouble(parameters, "frequencyAtCurves") ?? frequency;
    var kneePoints = PluginRuntime.GetOptionalDouble(parameters, "frequencyAtKneePoints");
    var frequencyOptions = PluginRuntime.GetParameter(parameters, "frequencyOptions") as JsonObject;
    var targetSurfaceName = PluginRuntime.GetOptionalString(parameters, "targetSurface");
    var rebuild = PluginRuntime.GetOptionalBool(parameters, "rebuild") ?? true;

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var corridor = CivilObjectUtils.FindCorridorByName(civilDoc, transaction, corridorName, OpenMode.ForWrite);
      var baseline = GetBaseline(corridor, baselineIndex);
      ValidateRegionRange(baseline, transaction, startStation, endStation, null);
      var assemblyId = FindAssemblyId(civilDoc, transaction, assemblyName);
      ObjectId? targetSurfaceId = string.IsNullOrWhiteSpace(targetSurfaceName)
        ? null
        : CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, targetSurfaceName!, OpenMode.ForRead).ObjectId;

      // Baseline has no AddRegion in Civil 3D 2026; regions are added through BaselineRegions.
      var regionName = $"{assemblyName} {startStation:F2}-{endStation:F2}";
      var region = baseline.BaselineRegions.Add(regionName, assemblyId, startStation, endStation);
      var newRegionIndex = baseline.BaselineRegions.IndexOf(region);
      ApplyRegionFrequency(region, frequency, frequencyAtCurves);
      ApplyFrequencyOptions(region, frequencyOptions);
      var surfaceTargetsAssigned = targetSurfaceId.HasValue ? AssignSurfaceTargets(region, targetSurfaceId.Value) : 0;

      if (rebuild) RebuildCorridorAndSurfaces(corridor, transaction);

      var warnings = new List<string>();
      // Civil 3D 2026 has no separate knee-point frequency.
      if (kneePoints.HasValue) warnings.Add("frequencyAtKneePoints is not supported by Civil 3D 2026 and was ignored.");
      AddUnassignedSurfaceWarning(region, warnings);

      return new Dictionary<string, object?>
      {
        ["corridorName"] = corridorName,
        ["baselineIndex"] = baselineIndex,
        ["regionIndex"] = newRegionIndex,
        ["surfaceTargetsAssigned"] = surfaceTargetsAssigned,
        ["unassignedTargets"] = DescribeUnassignedTargets(region),
        ["regionName"] = region.Name,
        ["assemblyName"] = assemblyName,
        ["startStation"] = startStation,
        ["endStation"] = endStation,
        ["frequency"] = frequency,
        ["rebuilt"] = rebuild,
        ["state"] = CorridorState(corridor),
        ["warnings"] = warnings,
        ["message"] = $"Region added to corridor '{corridorName}' at stations {startStation:F3}–{endStation:F3}.",
      };
    });
  }

  // -------------------------------------------------------------------------
  // createCorridor
  // -------------------------------------------------------------------------

  public static Task<object?> CreateCorridorAsync(JsonObject? parameters)
  {
    var corridorName = PluginRuntime.GetRequiredString(parameters, "corridorName");
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");
    var assemblyName = PluginRuntime.GetRequiredString(parameters, "assemblyName");
    var startStation = PluginRuntime.GetOptionalDouble(parameters, "startStation");
    var endStation = PluginRuntime.GetOptionalDouble(parameters, "endStation");
    var frequency = PluginRuntime.GetOptionalDouble(parameters, "frequency") ?? 10.0;
    var frequencyAtCurves = PluginRuntime.GetOptionalDouble(parameters, "frequencyAtCurves") ?? frequency;
    var frequencyOptions = PluginRuntime.GetParameter(parameters, "frequencyOptions") as JsonObject;
    var targetSurfaceName = PluginRuntime.GetOptionalString(parameters, "targetSurface");
    var styleName = PluginRuntime.GetOptionalString(parameters, "style");
    var codeSetStyleName = PluginRuntime.GetOptionalString(parameters, "codeSetStyle");
    var rebuild = PluginRuntime.GetOptionalBool(parameters, "rebuild") ?? true;
    var surfaceRequests = ReadCorridorSurfaceRequests(PluginRuntime.GetParameter(parameters, "corridorSurfaces") as JsonArray);
    if (!rebuild && surfaceRequests.Count > 0)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
        "corridorSurfaces need a built corridor (link codes exist only after a rebuild): omit rebuild:false or add the surfaces later with surface_add.");

    Func<Document, Autodesk.Civil.ApplicationServices.CivilDocument, Database, Transaction, object?> work = (doc, civilDoc, database, transaction) =>
    {
      foreach (ObjectId existingId in civilDoc.CorridorCollection)
      {
        var existing = CivilObjectUtils.GetRequiredObject<Corridor>(transaction, existingId, OpenMode.ForRead);
        if (string.Equals(existing.Name, corridorName, StringComparison.OrdinalIgnoreCase))
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"A corridor named '{corridorName}' already exists.");
      }

      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var profile = CivilObjectUtils.FindProfileByName(alignment, transaction, profileName, OpenMode.ForRead);
      var assemblyId = FindAssemblyId(civilDoc, transaction, assemblyName);
      var styleId = ResolveCorridorStyleId(civilDoc, transaction, styleName);
      var codeSetStyleId = ResolveCodeSetStyleId(civilDoc, transaction, codeSetStyleName);

      var start = startStation ?? alignment.StartingStation;
      var end = endStation ?? alignment.EndingStation;
      if (start >= end || start < alignment.StartingStation - StationTolerance || end > alignment.EndingStation + StationTolerance)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
          $"Stations {start:F3}–{end:F3} must be increasing and within alignment '{alignmentName}' ({alignment.StartingStation:F3}–{alignment.EndingStation:F3}).");

      ObjectId? targetSurfaceId = null;
      if (!string.IsNullOrWhiteSpace(targetSurfaceName))
        targetSurfaceId = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, targetSurfaceName!, OpenMode.ForRead).ObjectId;

      var corridorId = civilDoc.CorridorCollection.Add(corridorName, alignmentName, alignment.ObjectId, profile.ObjectId);
      var corridor = CivilObjectUtils.GetRequiredObject<Corridor>(transaction, corridorId, OpenMode.ForWrite);
      if (styleId.HasValue) corridor.StyleId = styleId.Value;
      if (codeSetStyleId.HasValue) corridor.CodeSetStyleId = codeSetStyleId.Value;
      var baseline = corridor.Baselines[0];
      var region = baseline.BaselineRegions.Add($"{assemblyName} {start:F2}-{end:F2}", assemblyId, start, end);
      ApplyRegionFrequency(region, frequency, frequencyAtCurves);
      ApplyFrequencyOptions(region, frequencyOptions);

      var surfaceTargetsAssigned = targetSurfaceId.HasValue ? AssignSurfaceTargets(region, targetSurfaceId.Value) : 0;

      var createdSurfaces = new List<Dictionary<string, object?>>();
      if (rebuild)
      {
        RebuildCorridorAndSurfaces(corridor, transaction);
        createdSurfaces = AddCorridorSurfaces(civilDoc, corridor, surfaceRequests, transaction, true);
      }

      var warnings = new List<string>();
      AddUnassignedSurfaceWarning(region, warnings);

      return new Dictionary<string, object?>
      {
        ["corridorName"] = corridor.Name,
        ["handle"] = CivilObjectUtils.GetHandle(corridor),
        ["alignmentName"] = alignmentName,
        ["profileName"] = profileName,
        ["assemblyName"] = assemblyName,
        ["regionName"] = region.Name,
        ["startStation"] = start,
        ["endStation"] = end,
        ["frequency"] = frequency,
        ["targetSurface"] = targetSurfaceName,
        ["surfaceTargetsAssigned"] = surfaceTargetsAssigned,
        ["style"] = CivilObjectUtils.GetName(transaction.GetObject(corridor.StyleId, OpenMode.ForRead)),
        ["codeSetStyle"] = corridor.CodeSetStyleName,
        ["corridorSurfaces"] = createdSurfaces,
        ["rebuilt"] = rebuild,
        ["warnings"] = warnings,
        ["state"] = CorridorState(corridor),
      };
    };

    return CivilExecution.WriteAsync(work);
  }

  // -------------------------------------------------------------------------
  // deleteCorridorRegion
  // -------------------------------------------------------------------------

  public static Task<object?> DeleteCorridorRegionAsync(JsonObject? parameters)
  {
    var corridorName = PluginRuntime.GetRequiredString(parameters, "corridorName");
    var baselineIndex = PluginRuntime.GetOptionalInt(parameters, "baselineIndex") ?? 0;
    var regionIndex = PluginRuntime.GetRequiredInt(parameters, "regionIndex");
    var rebuild = PluginRuntime.GetOptionalBool(parameters, "rebuild") ?? true;

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var corridor = CivilObjectUtils.FindCorridorByName(civilDoc, transaction, corridorName, OpenMode.ForWrite);
      var baseline = GetBaseline(corridor, baselineIndex);
      ValidateRegionIndex(corridorName, baselineIndex, baseline.BaselineRegions.Count, regionIndex);

      var region = baseline.BaselineRegions[regionIndex];
      var regionName = region.Name;
      var startStation = region.StartStation;
      var endStation = region.EndStation;

      // Baseline has no RemoveRegion/DeleteRegion in Civil 3D 2026; removal goes through BaselineRegions.
      baseline.BaselineRegions.RemoveAt(regionIndex);
      if (rebuild) RebuildCorridorAndSurfaces(corridor, transaction);

      return new Dictionary<string, object?>
      {
        ["corridorName"] = corridorName,
        ["baselineIndex"] = baselineIndex,
        ["deletedRegionIndex"] = regionIndex,
        ["deletedRegionName"] = regionName,
        ["deletedStartStation"] = startStation,
        ["deletedEndStation"] = endStation,
        ["rebuilt"] = rebuild,
        ["state"] = CorridorState(corridor),
        ["message"] = $"Region '{regionName}' deleted from corridor '{corridorName}'.",
      };
    });
  }

  // -------------------------------------------------------------------------
  // editCorridorRegion
  // -------------------------------------------------------------------------

  public static Task<object?> EditCorridorRegionAsync(JsonObject? parameters)
  {
    var corridorName = PluginRuntime.GetRequiredString(parameters, "corridorName");
    var baselineIndex = PluginRuntime.GetOptionalInt(parameters, "baselineIndex") ?? 0;
    var regionIndex = PluginRuntime.GetRequiredInt(parameters, "regionIndex");
    var startStation = PluginRuntime.GetOptionalDouble(parameters, "startStation");
    var endStation = PluginRuntime.GetOptionalDouble(parameters, "endStation");
    var assemblyName = PluginRuntime.GetOptionalString(parameters, "assemblyName");
    var frequency = PluginRuntime.GetOptionalDouble(parameters, "frequency");
    var frequencyAtCurves = PluginRuntime.GetOptionalDouble(parameters, "frequencyAtCurves");
    var frequencyOptions = PluginRuntime.GetParameter(parameters, "frequencyOptions") as JsonObject;
    var targetSurfaceName = PluginRuntime.GetOptionalString(parameters, "targetSurface");
    var rebuild = PluginRuntime.GetOptionalBool(parameters, "rebuild") ?? true;
    if (startStation == null && endStation == null && string.IsNullOrWhiteSpace(assemblyName) && frequency == null
      && frequencyAtCurves == null && frequencyOptions == null && string.IsNullOrWhiteSpace(targetSurfaceName))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
        "Nothing to edit: pass startStation, endStation, assemblyName, frequency, frequencyAtCurves, frequencyOptions or targetSurface.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var corridor = CivilObjectUtils.FindCorridorByName(civilDoc, transaction, corridorName, OpenMode.ForWrite);
      var baseline = GetBaseline(corridor, baselineIndex);
      ValidateRegionIndex(corridorName, baselineIndex, baseline.BaselineRegions.Count, regionIndex);

      var region = baseline.BaselineRegions[regionIndex];
      var oldAssemblyName = CivilObjectUtils.GetRequiredObject<CivilAssembly>(transaction, region.AssemblyId, OpenMode.ForRead).Name;
      var hasAutoName = region.Name == $"{oldAssemblyName} {region.StartStation:F2}-{region.EndStation:F2}";
      var newStart = startStation ?? region.StartStation;
      var newEnd = endStation ?? region.EndStation;
      if (startStation != null || endStation != null)
        ValidateRegionRange(baseline, transaction, newStart, newEnd, regionIndex);
      ObjectId? targetSurfaceId = string.IsNullOrWhiteSpace(targetSurfaceName)
        ? null
        : CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, targetSurfaceName!, OpenMode.ForRead).ObjectId;

      // Order matters: widening first avoids a transient start > end.
      if (newEnd > region.EndStation) { region.EndStation = newEnd; region.StartStation = newStart; }
      else { region.StartStation = newStart; region.EndStation = newEnd; }

      var assemblyChanged = false;
      if (!string.IsNullOrWhiteSpace(assemblyName))
      {
        var newAssemblyId = FindAssemblyId(civilDoc, transaction, assemblyName!);
        assemblyChanged = newAssemblyId != region.AssemblyId;
        region.AssemblyId = newAssemblyId;
      }

      if (frequency != null || frequencyAtCurves != null)
      {
        var setting = region.AppliedAssemblySetting;
        var tangents = frequency ?? setting.FrequencyAlongTangents;
        ApplyRegionFrequency(region, tangents, frequencyAtCurves ?? frequency ?? setting.FrequencyAlongCurves);
      }
      ApplyFrequencyOptions(region, frequencyOptions);

      var surfaceTargetsAssigned = targetSurfaceId.HasValue ? AssignSurfaceTargets(region, targetSurfaceId.Value) : 0;

      var assembly = CivilObjectUtils.GetRequiredObject<CivilAssembly>(transaction, region.AssemblyId, OpenMode.ForRead);
      // Only names generated by this plugin ("<assembly> <start>-<end>") are renamed; user names are kept.
      if (hasAutoName)
        region.Name = $"{assembly.Name} {region.StartStation:F2}-{region.EndStation:F2}";

      if (rebuild) RebuildCorridorAndSurfaces(corridor, transaction);

      var warnings = new List<string>();
      if (assemblyChanged || targetSurfaceId.HasValue) AddUnassignedSurfaceWarning(region, warnings);

      var finalSetting = region.AppliedAssemblySetting;
      return new Dictionary<string, object?>
      {
        ["corridorName"] = corridorName,
        ["baselineIndex"] = baselineIndex,
        ["regionIndex"] = regionIndex,
        ["regionName"] = region.Name,
        ["startStation"] = region.StartStation,
        ["endStation"] = region.EndStation,
        ["assemblyName"] = assembly.Name,
        ["frequency"] = finalSetting.FrequencyAlongTangents,
        ["frequencyAtCurves"] = finalSetting.FrequencyAlongCurves,
        ["surfaceTargetsAssigned"] = surfaceTargetsAssigned,
        ["unassignedTargets"] = DescribeUnassignedTargets(region),
        ["rebuilt"] = rebuild,
        ["state"] = CorridorState(corridor),
        ["warnings"] = warnings,
      };
    });
  }

  // -------------------------------------------------------------------------
  // addCorridorBaseline / deleteCorridorBaseline
  // -------------------------------------------------------------------------

  public static Task<object?> AddCorridorBaselineAsync(JsonObject? parameters)
  {
    var corridorName = PluginRuntime.GetRequiredString(parameters, "corridorName");
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");
    var baselineName = PluginRuntime.GetOptionalString(parameters, "baselineName");
    var assemblyName = PluginRuntime.GetOptionalString(parameters, "assemblyName");
    var startStation = PluginRuntime.GetOptionalDouble(parameters, "startStation");
    var endStation = PluginRuntime.GetOptionalDouble(parameters, "endStation");
    var frequency = PluginRuntime.GetOptionalDouble(parameters, "frequency") ?? 10.0;
    var frequencyAtCurves = PluginRuntime.GetOptionalDouble(parameters, "frequencyAtCurves") ?? frequency;
    var frequencyOptions = PluginRuntime.GetParameter(parameters, "frequencyOptions") as JsonObject;
    var targetSurfaceName = PluginRuntime.GetOptionalString(parameters, "targetSurface");
    var rebuild = PluginRuntime.GetOptionalBool(parameters, "rebuild") ?? true;

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var corridor = CivilObjectUtils.FindCorridorByName(civilDoc, transaction, corridorName, OpenMode.ForWrite);
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var profile = CivilObjectUtils.FindProfileByName(alignment, transaction, profileName, OpenMode.ForRead);
      var name = string.IsNullOrWhiteSpace(baselineName) ? $"Baseline - {alignmentName}" : baselineName!;
      foreach (Baseline existing in corridor.Baselines)
      {
        if (string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase))
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Corridor '{corridorName}' already has a baseline named '{name}'.");
      }

      ObjectId? assemblyId = string.IsNullOrWhiteSpace(assemblyName) ? null : FindAssemblyId(civilDoc, transaction, assemblyName!);
      ObjectId? targetSurfaceId = string.IsNullOrWhiteSpace(targetSurfaceName)
        ? null
        : CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, targetSurfaceName!, OpenMode.ForRead).ObjectId;
      var start = startStation ?? alignment.StartingStation;
      var end = endStation ?? alignment.EndingStation;
      if (assemblyId.HasValue
        && (start >= end || start < alignment.StartingStation - StationTolerance || end > alignment.EndingStation + StationTolerance))
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
          $"Stations {start:F3}–{end:F3} must be increasing and within alignment '{alignmentName}' ({alignment.StartingStation:F3}–{alignment.EndingStation:F3}).");

      var baseline = corridor.Baselines.Add(name, alignment.ObjectId, profile.ObjectId);
      var baselineIndex = corridor.Baselines.Count - 1;
      for (var i = 0; i < corridor.Baselines.Count; i++)
      {
        if (corridor.Baselines[i].Name == baseline.Name) { baselineIndex = i; break; }
      }

      Dictionary<string, object?>? regionInfo = null;
      var warnings = new List<string>();
      if (assemblyId.HasValue)
      {
        var region = baseline.BaselineRegions.Add($"{assemblyName} {start:F2}-{end:F2}", assemblyId.Value, start, end);
        ApplyRegionFrequency(region, frequency, frequencyAtCurves);
        ApplyFrequencyOptions(region, frequencyOptions);
        var assigned = targetSurfaceId.HasValue ? AssignSurfaceTargets(region, targetSurfaceId.Value) : 0;
        AddUnassignedSurfaceWarning(region, warnings);
        regionInfo = new Dictionary<string, object?>
        {
          ["regionName"] = region.Name,
          ["startStation"] = start,
          ["endStation"] = end,
          ["surfaceTargetsAssigned"] = assigned,
        };
      }
      else
      {
        warnings.Add("Baseline added without regions: add one with region_add (baselineIndex) before rebuilding.");
      }

      if (rebuild) RebuildCorridorAndSurfaces(corridor, transaction);

      return new Dictionary<string, object?>
      {
        ["corridorName"] = corridorName,
        ["baselineIndex"] = baselineIndex,
        ["baselineName"] = baseline.Name,
        ["alignmentName"] = alignmentName,
        ["profileName"] = profileName,
        ["region"] = regionInfo,
        ["rebuilt"] = rebuild,
        ["state"] = CorridorState(corridor),
        ["warnings"] = warnings,
      };
    });
  }

  public static Task<object?> DeleteCorridorBaselineAsync(JsonObject? parameters)
  {
    var corridorName = PluginRuntime.GetRequiredString(parameters, "corridorName");
    var baselineIndex = PluginRuntime.GetRequiredInt(parameters, "baselineIndex");
    var rebuild = PluginRuntime.GetOptionalBool(parameters, "rebuild") ?? true;

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var corridor = CivilObjectUtils.FindCorridorByName(civilDoc, transaction, corridorName, OpenMode.ForWrite);
      var baseline = GetBaseline(corridor, baselineIndex);
      if (corridor.Baselines.Count == 1)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
          $"Corridor '{corridorName}' has only one baseline; delete the corridor instead.");
      var deletedName = baseline.Name;
      corridor.Baselines.RemoveAt(baselineIndex);
      if (rebuild) RebuildCorridorAndSurfaces(corridor, transaction);
      return new Dictionary<string, object?>
      {
        ["corridorName"] = corridorName,
        ["deletedBaselineIndex"] = baselineIndex,
        ["deletedBaselineName"] = deletedName,
        ["rebuilt"] = rebuild,
        ["state"] = CorridorState(corridor),
      };
    });
  }

  // -------------------------------------------------------------------------
  // setCorridorStyle
  // -------------------------------------------------------------------------

  public static Task<object?> SetCorridorStyleAsync(JsonObject? parameters)
  {
    var corridorName = PluginRuntime.GetRequiredString(parameters, "corridorName");
    var styleName = PluginRuntime.GetOptionalString(parameters, "style");
    var codeSetStyleName = PluginRuntime.GetOptionalString(parameters, "codeSetStyle");
    if (string.IsNullOrWhiteSpace(styleName) && string.IsNullOrWhiteSpace(codeSetStyleName))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Pass style, codeSetStyle or both.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var corridor = CivilObjectUtils.FindCorridorByName(civilDoc, transaction, corridorName, OpenMode.ForWrite);
      var styleId = ResolveCorridorStyleId(civilDoc, transaction, styleName);
      var codeSetStyleId = ResolveCodeSetStyleId(civilDoc, transaction, codeSetStyleName);
      if (styleId.HasValue) corridor.StyleId = styleId.Value;
      if (codeSetStyleId.HasValue) corridor.CodeSetStyleId = codeSetStyleId.Value;
      return new Dictionary<string, object?>
      {
        ["corridorName"] = corridor.Name,
        ["style"] = CivilObjectUtils.GetName(transaction.GetObject(corridor.StyleId, OpenMode.ForRead)),
        ["codeSetStyle"] = corridor.CodeSetStyleName,
      };
    });
  }

  // -------------------------------------------------------------------------
  // exportCorridorFeatureLines
  // -------------------------------------------------------------------------

  public static Task<object?> ExportCorridorFeatureLinesAsync(JsonObject? parameters)
  {
    var corridorName = PluginRuntime.GetRequiredString(parameters, "corridorName");
    var baselineIndex = PluginRuntime.GetOptionalInt(parameters, "baselineIndex") ?? 0;
    var exportAs = (PluginRuntime.GetOptionalString(parameters, "exportAs") ?? "polyline3d").ToLowerInvariant();
    var siteName = PluginRuntime.GetOptionalString(parameters, "siteName");
    var dynamic = PluginRuntime.GetOptionalBool(parameters, "dynamic") ?? true;
    var layerName = PluginRuntime.GetOptionalString(parameters, "layer");
    var codes = ReadStringArray(PluginRuntime.GetParameter(parameters, "codes") as JsonArray);
    if (codes.Count == 0)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "codes must list at least one feature line code (see get_feature_lines).");
    if (exportAs != "polyline3d" && exportAs != "feature_line")
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "exportAs must be 'polyline3d' or 'feature_line'.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var corridor = CivilObjectUtils.FindCorridorByName(civilDoc, transaction, corridorName, OpenMode.ForWrite);
      var baseline = GetBaseline(corridor, baselineIndex);
      var map = baseline.MainBaselineFeatureLines.FeatureLineCollectionMap;
      var availableCodes = map.CodeNames();
      var unknown = codes.Where(code => !availableCodes.Contains(code, StringComparer.OrdinalIgnoreCase)).ToList();
      if (unknown.Count > 0)
        throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND",
          $"Feature line code(s) {string.Join(", ", unknown)} not found on baseline {baselineIndex} of corridor '{corridorName}'. {ResponseShapes.FormatAvailable(availableCodes)}");

      var siteId = ObjectId.Null;
      if (exportAs == "feature_line" && !string.IsNullOrWhiteSpace(siteName))
        siteId = FindSiteId(civilDoc, transaction, siteName!);
      if (!string.IsNullOrWhiteSpace(layerName))
      {
        var layerTable = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
        if (!layerTable.Has(layerName!))
          throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Layer '{layerName}' does not exist.");
      }

      var exported = new List<Dictionary<string, object?>>();
      foreach (var requested in codes)
      {
        var code = availableCodes.First(c => string.Equals(c, requested, StringComparison.OrdinalIgnoreCase));
        var collection = map[code];
        var pieceIndex = 0;
        foreach (CorridorFeatureLine featureLine in collection)
        {
          var ids = new List<ObjectId>();
          if (exportAs == "polyline3d")
          {
            foreach (ObjectId id in featureLine.ExportAsPolyline3dCollection()) ids.Add(id);
          }
          else
          {
            ids.Add(featureLine.ExportAsGradingFeatureLine(siteId, dynamic));
          }

          foreach (var id in ids.Where(id => !id.IsNull))
          {
            var entity = CivilObjectUtils.GetRequiredObject<AcDbEntity>(transaction, id, OpenMode.ForWrite);
            if (!string.IsNullOrWhiteSpace(layerName)) entity.Layer = layerName!;
            exported.Add(new Dictionary<string, object?>
            {
              ["code"] = code,
              ["piece"] = pieceIndex,
              ["handle"] = CivilObjectUtils.GetHandle(entity),
              ["type"] = exportAs,
              ["name"] = CivilObjectUtils.GetName(entity),
              ["layer"] = entity.Layer,
            });
          }
          pieceIndex++;
        }
      }

      return new Dictionary<string, object?>
      {
        ["corridorName"] = corridorName,
        ["baselineIndex"] = baselineIndex,
        ["exportAs"] = exportAs,
        ["dynamic"] = exportAs == "feature_line" ? dynamic : null,
        ["exported"] = exported,
        ["count"] = exported.Count,
      };
    });
  }

  // -------------------------------------------------------------------------
  // deleteCorridor
  // -------------------------------------------------------------------------

  public static Task<object?> DeleteCorridorAsync(JsonObject? parameters)
  {
    var corridorName = PluginRuntime.GetRequiredString(parameters, "corridorName");
    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var corridor = CivilObjectUtils.FindCorridorByName(civilDoc, transaction, corridorName, OpenMode.ForWrite);
      var surfaceNames = corridor.CorridorSurfaces.Cast<CorridorSurface>().Select(s => s.Name).ToList();
      // CorridorCollection has no Remove in Civil 3D 2026; erasing the corridor also drops its corridor surfaces.
      corridor.Erase();
      return new Dictionary<string, object?>
      {
        ["corridorName"] = corridorName,
        ["deletedCorridorSurfaces"] = surfaceNames,
        ["deleted"] = true,
      };
    });
  }

  // -------------------------------------------------------------------------
  // addCorridorSurfaces / editCorridorSurface / deleteCorridorSurface
  // -------------------------------------------------------------------------

  public static Task<object?> AddCorridorSurfacesAsync(JsonObject? parameters)
  {
    var corridorName = PluginRuntime.GetRequiredString(parameters, "corridorName");
    var requests = ReadCorridorSurfaceRequests(PluginRuntime.GetParameter(parameters, "corridorSurfaces") as JsonArray);
    var rebuild = PluginRuntime.GetOptionalBool(parameters, "rebuild") ?? true;
    if (requests.Count == 0)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "corridorSurfaces must contain at least one surface.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var corridor = CivilObjectUtils.FindCorridorByName(civilDoc, transaction, corridorName, OpenMode.ForWrite);
      EnsureBuiltForCodes(corridor, transaction, rebuild);
      var created = AddCorridorSurfaces(civilDoc, corridor, requests, transaction, rebuild);
      return new Dictionary<string, object?>
      {
        ["corridorName"] = corridorName,
        ["corridorSurfaces"] = created,
        ["rebuilt"] = rebuild,
        ["state"] = CorridorState(corridor),
      };
    });
  }

  // Link/feature-line codes are validated against the last build; with rebuild:false nothing is rebuilt,
  // so a corridor that was never built (no codes yet) cannot be validated.
  private static void EnsureBuiltForCodes(Corridor corridor, Transaction transaction, bool rebuild)
  {
    if (rebuild)
    {
      if (corridor.IsOutOfDate) RebuildCorridorAndSurfaces(corridor, transaction);
      return;
    }
    if (!corridor.GetLinkCodes().Any())
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
        $"Corridor '{corridor.Name}' has no built codes yet: rebuild it first or pass rebuild:true.");
  }

  public static Task<object?> EditCorridorSurfaceAsync(JsonObject? parameters)
  {
    var corridorName = PluginRuntime.GetRequiredString(parameters, "corridorName");
    var surfaceName = PluginRuntime.GetRequiredString(parameters, "corridorSurface");
    var rebuild = PluginRuntime.GetOptionalBool(parameters, "rebuild") ?? true;
    var options = new JsonObject
    {
      ["name"] = surfaceName,
      ["linkCodes"] = (PluginRuntime.GetParameter(parameters, "linkCodes") as JsonNode)?.DeepClone(),
      ["featureLineCodes"] = (PluginRuntime.GetParameter(parameters, "featureLineCodes") as JsonNode)?.DeepClone(),
      ["boundary"] = PluginRuntime.GetOptionalString(parameters, "boundary"),
      ["overhangCorrection"] = PluginRuntime.GetOptionalString(parameters, "overhangCorrection"),
      ["style"] = PluginRuntime.GetOptionalString(parameters, "style"),
      ["replaceBoundary"] = PluginRuntime.GetOptionalBool(parameters, "replaceBoundary"),
    };
    var request = ReadCorridorSurfaceRequest(options, false);
    if (request.LinkCodes.Count == 0 && request.FeatureLineCodes.Count == 0 && request.Boundary == null
      && request.OverhangCorrection == null && request.Style == null)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
        "Nothing to edit: pass linkCodes, featureLineCodes, boundary, overhangCorrection or style.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var corridor = CivilObjectUtils.FindCorridorByName(civilDoc, transaction, corridorName, OpenMode.ForWrite);
      EnsureBuiltForCodes(corridor, transaction, rebuild);
      var corridorSurface = corridor.CorridorSurfaces.Cast<CorridorSurface>()
        .FirstOrDefault(s => string.Equals(s.Name, surfaceName, StringComparison.OrdinalIgnoreCase))
        ?? throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND",
          $"Corridor surface '{surfaceName}' was not found on corridor '{corridorName}'.");

      ValidateSurfaceRequestCodes(corridor, request);
      var styleId = request.Style == null ? (ObjectId?)null
        : LookupUtils.GetRequiredNamedStyleId(civilDoc.Styles.SurfaceStyles, transaction, request.Style, "Surface style");
      var existingLinks = corridorSurface.LinkCodes();
      foreach (var code in request.LinkCodes.Where(c => !existingLinks.Contains(c, StringComparer.OrdinalIgnoreCase)))
        corridorSurface.AddLinkCode(code, true);
      var removedBoundaries = ApplySurfaceOptions(corridorSurface, request, styleId);
      if (rebuild) RebuildCorridorAndSurfaces(corridor, transaction);

      return new Dictionary<string, object?>
      {
        ["corridorName"] = corridorName,
        ["corridorSurface"] = DescribeCorridorSurface(corridorSurface),
        ["removedBoundaries"] = removedBoundaries,
        ["rebuilt"] = rebuild,
        ["state"] = CorridorState(corridor),
      };
    });
  }

  public static Task<object?> DeleteCorridorSurfaceAsync(JsonObject? parameters)
  {
    var corridorName = PluginRuntime.GetRequiredString(parameters, "corridorName");
    var surfaceName = PluginRuntime.GetRequiredString(parameters, "corridorSurface");
    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var corridor = CivilObjectUtils.FindCorridorByName(civilDoc, transaction, corridorName, OpenMode.ForWrite);
      var existing = corridor.CorridorSurfaces.Cast<CorridorSurface>()
        .FirstOrDefault(s => string.Equals(s.Name, surfaceName, StringComparison.OrdinalIgnoreCase))
        ?? throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND",
          $"Corridor surface '{surfaceName}' was not found on corridor '{corridorName}'.");
      var deletedName = existing.Name;
      corridor.CorridorSurfaces.Remove(deletedName);
      return new Dictionary<string, object?>
      {
        ["corridorName"] = corridorName,
        ["corridorSurface"] = deletedName,
        ["deleted"] = true,
      };
    });
  }

  // -------------------------------------------------------------------------
  // Helpers
  // -------------------------------------------------------------------------

  // In application context Corridor.Rebuild() leaves corridor-surface TINs empty (Civil 3D
  // builds them when a command ends), so each corridor surface is rebuilt explicitly.
  internal static void RebuildCorridorAndSurfaces(Corridor corridor, Transaction transaction)
  {
    corridor.Rebuild();
    foreach (CorridorSurface corridorSurface in corridor.CorridorSurfaces)
    {
      if (corridorSurface.SurfaceId.IsNull) continue;
      var surface = CivilObjectUtils.GetRequiredObject<CivilSurface>(transaction, corridorSurface.SurfaceId, OpenMode.ForWrite);
      surface.Rebuild();
    }
  }

  private static string CorridorState(Corridor corridor) => corridor.IsOutOfDate ? "out_of_date" : "built";

  private static Baseline GetBaseline(Corridor corridor, int index)
  {
    if (index < 0 || index >= corridor.Baselines.Count)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
        $"Baseline index {index} is out of range. Corridor '{corridor.Name}' has {corridor.Baselines.Count} baseline(s).");
    return corridor.Baselines[index];
  }

  private static void ValidateRegionIndex(string corridorName, int baselineIndex, int regionCount, int regionIndex)
  {
    if (regionIndex < 0 || regionIndex >= regionCount)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
        $"Region index {regionIndex} is out of range. Corridor '{corridorName}' baseline {baselineIndex} has {regionCount} region(s).");
  }

  // Same range rule as create, plus no overlap with the other regions of the baseline.
  private static void ValidateRegionRange(Baseline baseline, Transaction transaction, double start, double end, int? excludeIndex)
  {
    if (start >= end)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
        $"startStation ({start:F3}) must be lower than endStation ({end:F3}).");

    if (!baseline.IsFeatureLineBased() && !baseline.AlignmentId.IsNull)
    {
      var alignment = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, baseline.AlignmentId, OpenMode.ForRead);
      if (start < alignment.StartingStation - StationTolerance || end > alignment.EndingStation + StationTolerance)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
          $"Stations {start:F3}–{end:F3} must be within alignment '{alignment.Name}' ({alignment.StartingStation:F3}–{alignment.EndingStation:F3}).");
    }

    var occupied = new List<string>();
    var overlapping = new List<string>();
    var regions = baseline.BaselineRegions;
    for (var i = 0; i < regions.Count; i++)
    {
      if (excludeIndex.HasValue && i == excludeIndex.Value) continue;
      var other = regions[i];
      var description = $"#{i} '{other.Name}' {other.StartStation:F3}–{other.EndStation:F3}";
      occupied.Add(description);
      if (start < other.EndStation - StationTolerance && end > other.StartStation + StationTolerance)
        overlapping.Add(description);
    }
    if (overlapping.Count > 0)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
        $"Stations {start:F3}–{end:F3} overlap region(s) {string.Join("; ", overlapping)}. Occupied: {string.Join("; ", occupied)}.");
  }

  private static ObjectId FindAssemblyId(
    Autodesk.Civil.ApplicationServices.CivilDocument civilDoc, Transaction transaction, string assemblyName)
  {
    foreach (ObjectId aid in civilDoc.AssemblyCollection)
    {
      var asm = CivilObjectUtils.GetRequiredObject<CivilAssembly>(transaction, aid, OpenMode.ForRead);
      if (string.Equals(asm.Name, assemblyName, StringComparison.OrdinalIgnoreCase))
        return aid;
    }
    throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Assembly '{assemblyName}' was not found.");
  }

  private static ObjectId? ResolveCorridorStyleId(
    Autodesk.Civil.ApplicationServices.CivilDocument civilDoc, Transaction transaction, string? styleName) =>
    string.IsNullOrWhiteSpace(styleName)
      ? null
      : LookupUtils.GetRequiredNamedStyleId(civilDoc.Styles.CorridorStyles, transaction, styleName!, "Corridor style");

  private static ObjectId? ResolveCodeSetStyleId(
    Autodesk.Civil.ApplicationServices.CivilDocument civilDoc, Transaction transaction, string? styleName) =>
    string.IsNullOrWhiteSpace(styleName)
      ? null
      : LookupUtils.GetRequiredNamedStyleId(civilDoc.Styles.CodeSetStyles, transaction, styleName!, "Code set style");

  private static ObjectId FindSiteId(
    Autodesk.Civil.ApplicationServices.CivilDocument civilDoc, Transaction transaction, string siteName)
  {
    var available = new List<string>();
    foreach (ObjectId siteId in civilDoc.GetSiteIds())
    {
      var name = CivilObjectUtils.GetName(transaction.GetObject(siteId, OpenMode.ForRead)) ?? string.Empty;
      if (string.Equals(name, siteName, StringComparison.OrdinalIgnoreCase)) return siteId;
      available.Add(name);
    }
    throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND",
      $"Site '{siteName}' was not found. {ResponseShapes.FormatAvailable(available)}");
  }

  private static void ApplyRegionFrequency(BaselineRegion region, double frequency, double frequencyAtCurves)
  {
    var setting = region.AppliedAssemblySetting;
    setting.FrequencyAlongTangents = frequency;
    setting.FrequencyAlongCurves = frequencyAtCurves;
    setting.FrequencyAlongSpirals = frequencyAtCurves;
    setting.FrequencyAlongProfileCurves = frequencyAtCurves;
  }

  private static void ApplyFrequencyOptions(BaselineRegion region, JsonObject? options)
  {
    if (options == null) return;
    var setting = region.AppliedAssemblySetting;
    bool? Flag(string key) => options[key]?.GetValue<bool>();
    if (Flag("atHorizontalGeometryPoints") is bool h) setting.AppliedAtHorizontalGeometryPoints = h;
    if (Flag("atSuperelevationCriticalPoints") is bool s) setting.AppliedAtSuperelevationCriticalPoints = s;
    if (Flag("atProfileGeometryPoints") is bool p) setting.AppliedAtProfileGeometryPoints = p;
    if (Flag("atProfileHighLowPoints") is bool hl) setting.AppliedAtProfileHighLowPoints = hl;
    if (Flag("atOffsetTargetGeometryPoints") is bool o) setting.AppliedAtOffsetTargetGeometryPoints = o;
    if (Flag("adjacentToOffsetTargetStartEnd") is bool a) setting.AppliedAdjacentToOffsetTargetStartEnd = a;
  }

  private static int AssignSurfaceTargets(BaselineRegion region, ObjectId surfaceId)
  {
    var targets = region.GetTargets();
    var assigned = 0;
    foreach (SubassemblyTargetInfo info in targets)
    {
      if (info.TargetType != SubassemblyLogicalNameType.Surface) continue;
      var ids = new ObjectIdCollection();
      ids.Add(surfaceId);
      info.TargetIds = ids;
      assigned++;
    }
    if (assigned > 0)
      region.SetTargets(targets);
    return assigned;
  }

  private static bool IsUnassigned(SubassemblyTargetInfo info) =>
    info.TargetIds == null || !info.TargetIds.Cast<ObjectId>().Any(id => !id.IsNull);

  // Width/offset and elevation targets are optional (the subassembly falls back to its own values);
  // only surface targets leave daylight/slopes without ground, so only those are reported.
  private static List<Dictionary<string, object?>> DescribeUnassignedTargets(BaselineRegion region) =>
    region.GetTargets().Cast<SubassemblyTargetInfo>()
      .Where(info => info.TargetType == SubassemblyLogicalNameType.Surface && IsUnassigned(info))
      .Select(info => new Dictionary<string, object?>
      {
        ["parameterName"] = info.LogicalName,
        ["subassemblyName"] = info.SubassemblyName,
        ["targetType"] = info.TargetType.ToString(),
      })
      .ToList();

  private static void AddUnassignedSurfaceWarning(BaselineRegion region, List<string> warnings)
  {
    var missing = region.GetTargets().Cast<SubassemblyTargetInfo>()
      .Where(info => info.TargetType == SubassemblyLogicalNameType.Surface && IsUnassigned(info))
      .Select(info => $"{info.LogicalName} ({info.SubassemblyName})")
      .ToList();
    if (missing.Count > 0)
      warnings.Add($"Surface target(s) without a surface: {string.Join(", ", missing)}. Daylight/slopes will not reach the ground; pass targetSurface.");
  }

  // ---- Corridor surfaces ----

  private sealed record CorridorSurfaceRequest(
    string Name,
    List<string> LinkCodes,
    List<string> FeatureLineCodes,
    string? Boundary,
    OverhangCorrectionType? OverhangCorrection,
    string? Style,
    bool ReplaceBoundary);

  private static List<CorridorSurfaceRequest> ReadCorridorSurfaceRequests(JsonArray? node)
  {
    var requests = new List<CorridorSurfaceRequest>();
    if (node == null) return requests;
    foreach (var item in node)
    {
      if (item is not JsonObject obj) continue;
      requests.Add(ReadCorridorSurfaceRequest(obj, true));
    }
    return requests;
  }

  private static CorridorSurfaceRequest ReadCorridorSurfaceRequest(JsonObject obj, bool defaultTopLink)
  {
    var name = obj["name"]?.GetValue<string>();
    if (string.IsNullOrWhiteSpace(name))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Each corridorSurfaces entry needs a name.");
    var codes = ReadStringArray(obj["linkCodes"] as JsonArray);
    if (codes.Count == 0 && defaultTopLink) codes.Add("Top");
    var overhangText = obj["overhangCorrection"]?.GetValue<string>();
    OverhangCorrectionType? overhang = overhangText?.Trim().ToLowerInvariant() switch
    {
      null or "" => null,
      "none" => OverhangCorrectionType.None,
      "top" or "top_links" => OverhangCorrectionType.TopLinks,
      "bottom" or "bottom_links" => OverhangCorrectionType.BottomLinks,
      _ => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
        $"overhangCorrection '{overhangText}' is invalid: use none, top_links or bottom_links."),
    };
    var boundary = obj["boundary"]?.GetValue<string>();
    var style = obj["style"]?.GetValue<string>();
    return new CorridorSurfaceRequest(
      name!,
      codes,
      ReadStringArray(obj["featureLineCodes"] as JsonArray),
      string.IsNullOrWhiteSpace(boundary) ? null : boundary!.Trim(),
      overhang,
      string.IsNullOrWhiteSpace(style) ? null : style,
      obj["replaceBoundary"]?.GetValue<bool>() ?? true);
  }

  private static List<string> ReadStringArray(JsonArray? node) =>
    node?
      .Select(code => code?.GetValue<string>())
      .Where(code => !string.IsNullOrWhiteSpace(code))
      .Select(code => code!)
      .ToList() ?? new List<string>();

  private static bool IsExtentsBoundary(string boundary) =>
    string.Equals(boundary, "extents", StringComparison.OrdinalIgnoreCase)
    || string.Equals(boundary, "corridor_extents", StringComparison.OrdinalIgnoreCase);

  private static void ValidateSurfaceRequestCodes(Corridor corridor, CorridorSurfaceRequest request)
  {
    var availableLinkCodes = corridor.GetLinkCodes();
    var unknownLinks = request.LinkCodes
      .Where(code => !availableLinkCodes.Contains(code, StringComparer.OrdinalIgnoreCase))
      .ToList();
    if (unknownLinks.Count > 0)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
        $"Link code(s) {string.Join(", ", unknownLinks)} are not produced by corridor '{corridor.Name}'. {ResponseShapes.FormatAvailable(availableLinkCodes)}");

    var featureCodes = corridor.FeatureLineCodeInfos.Cast<FeatureLineCodeInfo>().Select(info => info.CodeName).ToList();
    var wanted = request.FeatureLineCodes.ToList();
    if (request.Boundary != null && !IsExtentsBoundary(request.Boundary)) wanted.Add(request.Boundary);
    var unknownFeatures = wanted
      .Where(code => !featureCodes.Contains(code, StringComparer.OrdinalIgnoreCase))
      .ToList();
    if (unknownFeatures.Count > 0)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
        $"Feature line code(s) {string.Join(", ", unknownFeatures)} are not produced by corridor '{corridor.Name}' (boundary accepts 'extents' or a feature line code). {ResponseShapes.FormatAvailable(featureCodes)}");
  }

  private static List<string> ApplySurfaceOptions(CorridorSurface corridorSurface, CorridorSurfaceRequest request, ObjectId? styleId)
  {
    var removed = new List<string>();
    if (styleId.HasValue) corridorSurface.SurfaceStyleId = styleId.Value;
    var existingFeatures = corridorSurface.FeatureLineCodes();
    foreach (var code in request.FeatureLineCodes.Where(c => !existingFeatures.Contains(c, StringComparer.OrdinalIgnoreCase)))
      corridorSurface.AddFeatureLineCode(code);
    if (request.OverhangCorrection.HasValue) corridorSurface.OverhangCorrection = request.OverhangCorrection.Value;
    if (request.Boundary == null) return removed;

    var boundaryName = IsExtentsBoundary(request.Boundary) ? "Corridor extents" : $"Boundary - {request.Boundary}";
    // Two outside boundaries clip the surface to their intersection, so a new one replaces the others by default.
    foreach (var existingName in corridorSurface.Boundaries.BoundaryNames())
    {
      var sameName = string.Equals(existingName, boundaryName, StringComparison.OrdinalIgnoreCase);
      var isOuter = corridorSurface.Boundaries[existingName].BoundaryType == CorridorSurfaceBoundaryType.OutsideBoundary;
      if (sameName || (request.ReplaceBoundary && isOuter))
      {
        corridorSurface.Boundaries.Remove(existingName);
        if (!sameName) removed.Add(existingName);
      }
    }
    var boundary = IsExtentsBoundary(request.Boundary)
      ? corridorSurface.Boundaries.AddCorridorExtentsBoundary(boundaryName)
      : corridorSurface.Boundaries.Add(boundaryName, request.Boundary);
    // Live 11-25: the extents (shrink-wrap) boundary is always outside and its setter throws.
    if (!boundary.IsCorridorExtents)
      boundary.BoundaryType = CorridorSurfaceBoundaryType.OutsideBoundary;
    return removed;
  }

  private static Dictionary<string, object?> DescribeCorridorSurface(CorridorSurface corridorSurface) => new()
  {
    ["name"] = corridorSurface.Name,
    ["linkCodes"] = corridorSurface.LinkCodes(),
    ["featureLineCodes"] = corridorSurface.FeatureLineCodes(),
    ["boundaries"] = corridorSurface.Boundaries.BoundaryNames(),
    ["overhangCorrection"] = corridorSurface.OverhangCorrection.ToString(),
  };

  // Link codes (Top, Datum, ...) only exist once the corridor has been built, so the
  // corridor must already be rebuilt when this runs; it rebuilds again to build the surfaces.
  private static List<Dictionary<string, object?>> AddCorridorSurfaces(
    Autodesk.Civil.ApplicationServices.CivilDocument civilDoc,
    Corridor corridor, List<CorridorSurfaceRequest> requests, Transaction transaction, bool rebuild)
  {
    var created = new List<Dictionary<string, object?>>();
    if (requests.Count == 0) return created;

    var existingNames = corridor.CorridorSurfaces.Cast<CorridorSurface>().Select(s => s.Name).ToList();
    var styleIds = new Dictionary<CorridorSurfaceRequest, ObjectId?>();
    foreach (var request in requests)
    {
      if (existingNames.Contains(request.Name, StringComparer.OrdinalIgnoreCase)
        || requests.Count(r => string.Equals(r.Name, request.Name, StringComparison.OrdinalIgnoreCase)) > 1)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
          $"Corridor '{corridor.Name}' already has (or would get twice) a surface named '{request.Name}'.");
      ValidateSurfaceRequestCodes(corridor, request);
      styleIds[request] = request.Style == null
        ? null
        : LookupUtils.GetRequiredNamedStyleId(civilDoc.Styles.SurfaceStyles, transaction, request.Style, "Surface style");
    }

    foreach (var request in requests)
    {
      PluginLog.Info("Corridor", $"[{corridor.Name}] adding corridor surface '{request.Name}'");
      var corridorSurface = corridor.CorridorSurfaces.Add(request.Name);
      foreach (var code in request.LinkCodes)
        corridorSurface.AddLinkCode(code, true);
      ApplySurfaceOptions(corridorSurface, request, styleIds[request]);
      created.Add(DescribeCorridorSurface(corridorSurface));
    }

    if (rebuild)
    {
      PluginLog.Info("Corridor", $"[{corridor.Name}] rebuilding with {created.Count} new surface(s)");
      RebuildCorridorAndSurfaces(corridor, transaction);
    }
    return created;
  }

  // ---- Target mappings ----

  private static List<Dictionary<string, object?>> ReadTargetMappings(
    BaselineRegion region, Transaction transaction)
  {
    var mappings = new List<Dictionary<string, object?>>();
    foreach (SubassemblyTargetInfo info in region.GetTargets())
    {
      var targetNames = (info.TargetIds?.Cast<ObjectId>() ?? Enumerable.Empty<ObjectId>())
        .Where(id => !id.IsNull)
        .Select(id =>
        {
          var obj = transaction.GetObject(id, OpenMode.ForRead);
          return CivilObjectUtils.GetName(obj) ?? CivilObjectUtils.GetHandle(obj);
        })
        .ToList();

      mappings.Add(new Dictionary<string, object?>
      {
        ["parameterName"] = info.LogicalName,
        ["displayName"] = info.DisplayName,
        ["subassemblyName"] = info.SubassemblyName,
        ["targetType"] = info.TargetType.ToString(),
        ["targetName"] = targetNames.FirstOrDefault(),
        ["targetNames"] = targetNames,
      });
    }

    return mappings;
  }

  private static ObjectId ResolveTargetObjectId(
    Autodesk.Civil.ApplicationServices.CivilDocument civilDoc,
    Database database,
    Transaction transaction, string kind, string? targetName, string? targetHandle, string? alignmentName)
  {
    if (!string.IsNullOrWhiteSpace(targetHandle) || kind == "polyline")
    {
      var handle = string.IsNullOrWhiteSpace(targetHandle) ? targetName! : targetHandle!;
      var id = ResolveHandle(database, handle)
        ?? throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"No object with handle '{handle}'.");
      var obj = transaction.GetObject(id, OpenMode.ForRead);
      var actualKind = ClassifyTarget(obj);
      if (actualKind != kind)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
          $"Handle '{handle}' is a {obj.GetType().Name}, not a {kind}.");
      return id;
    }

    switch (kind)
    {
      case "surface":
        foreach (ObjectId id in civilDoc.GetSurfaceIds())
        {
          var s = CivilObjectUtils.GetRequiredObject<CivilSurface>(transaction, id, OpenMode.ForRead);
          if (string.Equals(s.Name, targetName, StringComparison.OrdinalIgnoreCase)) return id;
        }
        break;
      case "alignment":
        foreach (ObjectId id in civilDoc.GetAlignmentIds())
        {
          var a = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, id, OpenMode.ForRead);
          if (string.Equals(a.Name, targetName, StringComparison.OrdinalIgnoreCase)) return id;
        }
        break;
      case "profile":
        return ResolveProfileTarget(civilDoc, transaction, targetName!, alignmentName);
      case "featureline":
        return ResolveFeatureLineTarget(database, transaction, targetName!);
      default:
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
          $"targetType '{kind}' is not supported: use surface, alignment, profile, polyline or featureline.");
    }
    throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Target object '{targetName}' of type '{kind}' was not found.");
  }

  // Profile names repeat across alignments ("Rasante" on every street), so an ambiguous name is an error.
  private static ObjectId ResolveProfileTarget(
    Autodesk.Civil.ApplicationServices.CivilDocument civilDoc, Transaction transaction, string profileName, string? alignmentName)
  {
    var matches = new List<(ObjectId Id, string AlignmentName)>();
    foreach (ObjectId aid in civilDoc.GetAlignmentIds())
    {
      var alignment = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, aid, OpenMode.ForRead);
      if (!string.IsNullOrWhiteSpace(alignmentName)
        && !string.Equals(alignment.Name, alignmentName, StringComparison.OrdinalIgnoreCase))
        continue;
      foreach (ObjectId pid in alignment.GetProfileIds())
      {
        var p = CivilObjectUtils.GetRequiredObject<Profile>(transaction, pid, OpenMode.ForRead);
        if (string.Equals(p.Name, profileName, StringComparison.OrdinalIgnoreCase)) matches.Add((pid, alignment.Name));
      }
    }
    if (matches.Count == 1) return matches[0].Id;
    if (matches.Count == 0)
      throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND",
        $"Profile '{profileName}' was not found{(string.IsNullOrWhiteSpace(alignmentName) ? "" : $" on alignment '{alignmentName}'")}.");
    throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
      $"Profile name '{profileName}' exists on several alignments ({string.Join(", ", matches.Select(m => m.AlignmentName))}): pass alignmentName in the target.");
  }

  private static ObjectId ResolveFeatureLineTarget(Database database, Transaction transaction, string name)
  {
    var modelSpace = (BlockTableRecord)transaction.GetObject(CivilObjectUtils.GetModelSpaceBlockId(database, transaction), OpenMode.ForRead);
    var matches = new List<ObjectId>();
    var featureLineClass = Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(CivilFeatureLine));
    foreach (ObjectId id in modelSpace)
    {
      if (!id.ObjectClass.IsDerivedFrom(featureLineClass)) continue;
      if (transaction.GetObject(id, OpenMode.ForRead) is not CivilFeatureLine featureLine) continue;
      if (string.Equals(CivilObjectUtils.GetName(featureLine), name, StringComparison.OrdinalIgnoreCase)) matches.Add(id);
    }
    if (matches.Count == 1) return matches[0];
    if (matches.Count == 0)
      throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Feature line '{name}' was not found in model space.");
    throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
      $"{matches.Count} feature lines are named '{name}': pass targetHandle.");
  }

  private static ObjectId? ResolveHandle(Database database, string handleText)
  {
    if (!long.TryParse(handleText.Trim(), System.Globalization.NumberStyles.HexNumber, null, out var value)) return null;
    return database.TryGetObjectId(new Handle(value), out var id) && !id.IsErased ? id : null;
  }

  private static string ClassifyTarget(AcDbObject obj) => obj switch
  {
    CivilSurface => "surface",
    Alignment => "alignment",
    Profile => "profile",
    CivilFeatureLine => "featureline",
    Polyline or Polyline2d or Polyline3d => "polyline",
    _ => obj.GetType().Name.ToLowerInvariant(),
  };

  private static readonly string[] HorizontalTargetKinds = { "alignment", "polyline", "polyline3d", "featureline" };
  private static readonly string[] VerticalTargetKinds = { "profile", "polyline3d", "featureline" };

  private static bool IsCompatibleTarget(SubassemblyLogicalNameType targetType, string kind) => targetType switch
  {
    SubassemblyLogicalNameType.Surface => kind == "surface",
    SubassemblyLogicalNameType.Offset or SubassemblyLogicalNameType.Alignment => HorizontalTargetKinds.Contains(kind),
    SubassemblyLogicalNameType.Elevation or SubassemblyLogicalNameType.Profile => VerticalTargetKinds.Contains(kind),
    _ => true,
  };

  // Matches by logical name, display name or subassembly name; a logical name such as
  // the daylight surface is shared by both sides, so one entry may update several targets.
  // A match by subassembly name alone covers every target of that subassembly (width and
  // elevation mixed), so incompatible ones are skipped instead of failing the whole call.
  private static int ApplyTargetMapping(SubassemblyTargetInfoCollection targets, TargetRequest request)
  {
    var matched = 0;
    string? skippedIncompatible = null;
    foreach (SubassemblyTargetInfo info in targets)
    {
      if (!string.IsNullOrWhiteSpace(request.SubassemblyFilter)
        && info.SubassemblyName.IndexOf(request.SubassemblyFilter, StringComparison.OrdinalIgnoreCase) < 0)
        continue;
      var byTargetName = string.Equals(info.LogicalName, request.ParameterName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(info.DisplayName, request.ParameterName, StringComparison.OrdinalIgnoreCase);
      if (!byTargetName && !string.Equals(info.SubassemblyName, request.ParameterName, StringComparison.OrdinalIgnoreCase))
        continue;
      if (!IsCompatibleTarget(info.TargetType, request.CompatibilityKind))
      {
        var message = $"Target '{info.LogicalName}' of {info.SubassemblyName} expects a {info.TargetType} target; '{request.Label}' is a {DescribeKind(request.CompatibilityKind)}.";
        if (byTargetName) throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", message);
        skippedIncompatible ??= message;
        continue;
      }
      var ids = new ObjectIdCollection();
      ids.Add(request.TargetId);
      info.TargetIds = ids;
      matched++;
    }
    if (matched == 0 && skippedIncompatible != null)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"No compatible target in subassembly '{request.ParameterName}'. {skippedIncompatible}");
    return matched;
  }

  private static string DescribeKind(string kind) => kind switch
  {
    "polyline" => "2D polyline (elevation targets need a 3D polyline or a feature line)",
    "polyline3d" => "3D polyline",
    _ => kind,
  };

  private static IEnumerable<string> DescribeTargets(SubassemblyTargetInfoCollection targets)
  {
    foreach (SubassemblyTargetInfo info in targets)
      yield return $"{info.LogicalName} ({info.SubassemblyName}, {info.TargetType})";
  }
}
