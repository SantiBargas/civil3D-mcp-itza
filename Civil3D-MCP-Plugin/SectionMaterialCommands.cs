using System.Text.Json.Nodes;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;

namespace Civil3DMcpPlugin;

/// <summary>
/// QTO material lists of a sample line group: cut/fill between a base (existing ground) and a
/// compare (design/datum) surface, with areas and average-end-area volumes per sample line.
/// </summary>
public static class SectionMaterialCommands
{
  private const string DefaultListName = "Movimiento de suelos";
  private const string DefaultMaterialName = "Excavacion";

  public static Task<object?> CreateSectionMaterialListAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var sampleLineGroupName = PluginRuntime.GetRequiredString(parameters, "sampleLineGroupName");
    var listName = PluginRuntime.GetOptionalString(parameters, "listName");
    var materialName = PluginRuntime.GetOptionalString(parameters, "materialName");
    var baseSurfaceName = PluginRuntime.GetRequiredString(parameters, "baseSurface");
    var compareSurfaceName = PluginRuntime.GetRequiredString(parameters, "compareSurface");
    var quantityTypeText = PluginRuntime.GetOptionalString(parameters, "quantityType") ?? "Earthwork";
    if (!Enum.TryParse<MaterialQuantityType>(quantityTypeText, ignoreCase: true, out var quantityType))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Invalid quantityType '{quantityTypeText}'. Use {string.Join(", ", Enum.GetNames<MaterialQuantityType>())}.");
    if (string.Equals(baseSurfaceName, compareSurfaceName, StringComparison.OrdinalIgnoreCase))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "baseSurface and compareSurface must be different surfaces.");

    var effectiveListName = string.IsNullOrWhiteSpace(listName) ? DefaultListName : listName!;
    var effectiveMaterialName = string.IsNullOrWhiteSpace(materialName) ? DefaultMaterialName : materialName!;

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var group = SectionCommands.FindSampleLineGroup(alignment, transaction, sampleLineGroupName);
      var baseSurface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, baseSurfaceName, OpenMode.ForRead);
      var compareSurface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, compareSurfaceName, OpenMode.ForRead);
      // Live 11-25: GetSectionSources on a group open for read is a fatal eNotOpenForWrite.
      group.UpgradeOpen();
      // A surface that is not a sampled source of the group yields zero areas and silently empty volumes.
      var sources = group.GetSectionSources().Cast<SectionSource>().ToList();
      var sampledNames = sources.Where(source => source.IsSampled).Select(source => source.SourceName).ToList();
      foreach (var surface in new[] { baseSurface, compareSurface })
      {
        var matches = sources.Where(source =>
          source.SourceId == surface.ObjectId
          || string.Equals(source.SourceName, surface.Name, StringComparison.OrdinalIgnoreCase));
        if (!matches.Any(source => source.IsSampled))
        {
          throw new JsonRpcDispatchException(
            "CIVIL3D.INVALID_INPUT",
            $"Surface '{surface.Name}' is not sampled by sample line group '{group.Name}'. Recreate the sample lines with it in surfaces. Sampled sources ({ResponseShapes.FormatAvailable(sampledNames)})");
        }
      }

      var lists = group.MaterialLists;
      foreach (QTOMaterialList existing in lists)
      {
        if (string.Equals(existing.Name, effectiveListName, StringComparison.OrdinalIgnoreCase))
          throw new JsonRpcDispatchException("CIVIL3D.CONFLICT", $"Material list '{effectiveListName}' already exists in sample line group '{group.Name}'. Use another listName.");
      }

      var list = lists.Add(effectiveListName);
      var material = list.Add(effectiveMaterialName);
      material.QuantityType = quantityType;
      var baseItem = material.Add(baseSurface.ObjectId);
      var compareItem = material.Add(compareSurface.ObjectId);
      // Live 11-25: CutFill rejects surface Base/Compare conditions (ArgumentException); Earthwork accepts them.
      try
      {
        baseItem.Condition = MaterialConditionType.Base;
        compareItem.Condition = MaterialConditionType.Compare;
      }
      catch (Exception ex) when (ex is not JsonRpcDispatchException)
      {
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"quantityType '{quantityType}' rejected base/compare surfaces ({ex.Message}). Use Earthwork. The transaction was not committed.");
      }

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["sampleLineGroupName"] = group.Name,
        ["listName"] = list.Name,
        ["materialName"] = material.Name,
        ["quantityType"] = material.QuantityType.ToString(),
        ["baseSurface"] = baseSurface.Name,
        ["compareSurface"] = compareSurface.Name,
        ["volumeMethod"] = lists.VolumeCalculationMethodType.ToString(),
        ["created"] = true,
      };
    });
  }

  public static Task<object?> GetSectionMaterialVolumesAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var sampleLineGroupName = PluginRuntime.GetRequiredString(parameters, "sampleLineGroupName");
    var listName = PluginRuntime.GetOptionalString(parameters, "listName");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var group = SectionCommands.FindSampleLineGroup(alignment, transaction, sampleLineGroupName);
      var lists = group.MaterialLists.Cast<QTOMaterialList>().ToList();
      if (lists.Count == 0)
        throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Sample line group '{group.Name}' has no material lists. Create one with material_list_create.");

      var selected = string.IsNullOrWhiteSpace(listName)
        ? lists
        : lists.Where(l => string.Equals(l.Name, listName, StringComparison.OrdinalIgnoreCase)).ToList();
      if (selected.Count == 0)
        throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Material list '{listName}' not found. {ResponseShapes.FormatAvailable(lists.Select(l => l.Name))}");

      var mappingNames = group.GetQTOMappingNames() ?? Array.Empty<string>();
      var results = selected.Select(list =>
      {
        // The QTO result API is keyed by "mapping" guid; for material lists it is the list's own mapping.
        var mappingGuid = mappingNames.Contains(list.Name, StringComparer.OrdinalIgnoreCase)
          ? group.GetMappingGuid(mappingNames.First(n => string.Equals(n, list.Name, StringComparison.OrdinalIgnoreCase)))
          : list.Guid;
        var total = group.GetTotalVolumeResultDataForMaterialList(mappingGuid);
        var stations = (total.GetResultsAlongSampleLines() ?? Array.Empty<QTOSectionalResult>())
          .OrderBy(r => r.Station)
          .Select(r => new Dictionary<string, object?>
          {
            ["station"] = Math.Round(r.Station, 3),
            ["sampleLineName"] = r.SampleLineName,
            ["cutArea"] = Math.Round(r.AreaResult.CutArea, 3),
            ["fillArea"] = Math.Round(r.AreaResult.FillArea, 3),
            ["cutVolume"] = Math.Round(r.VolumeResult.IncrementalCutVolume, 3),
            ["fillVolume"] = Math.Round(r.VolumeResult.IncrementalFillVolume, 3),
            ["cumulativeCut"] = Math.Round(r.VolumeResult.CumulativeCutVolume, 3),
            ["cumulativeFill"] = Math.Round(r.VolumeResult.CumulativeFillVolume, 3),
          })
          .ToList();
        var last = stations.LastOrDefault();
        var entry = new Dictionary<string, object?>
        {
          ["listName"] = list.Name,
          ["materials"] = list.Cast<QTOMaterial>().Select(m => m.Name).ToList(),
          ["stations"] = stations,
          ["totalCut"] = last?["cumulativeCut"],
          ["totalFill"] = last?["cumulativeFill"],
        };
        if (last == null)
        {
          entry["warning"] = "No results along the sample lines: rebuild the sample lines/sections and query again.";
        }
        return entry;
      }).ToList();

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["sampleLineGroupName"] = group.Name,
        ["volumeMethod"] = group.MaterialLists.VolumeCalculationMethodType.ToString(),
        ["units"] = new Dictionary<string, object?>
        {
          ["area"] = $"{CivilObjectUtils.LinearUnits(database)}2",
          ["volume"] = $"{CivilObjectUtils.LinearUnits(database)}3",
        },
        ["materialLists"] = results,
      };
    });
  }
}
