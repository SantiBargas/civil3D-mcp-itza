using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil.DatabaseServices;
using System.Text.Json.Nodes;

namespace Civil3DMcpPlugin;

/// <summary>
/// Editing commands for Civil 3D horizontal alignments:
/// add_tangent, add_curve, add_spiral, delete_entity,
/// set_station_equation, get_station_offset,
/// offset_create, widen_transition.
/// </summary>
public static class AlignmentEditCommands
{
  // ─── alignmentAddTangent ──────────────────────────────────────────────────

  public static Task<object?> AddTangentAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var startX = PluginRuntime.GetRequiredDouble(parameters, "startX");
    var startY = PluginRuntime.GetRequiredDouble(parameters, "startY");
    var endX = PluginRuntime.GetRequiredDouble(parameters, "endX");
    var endY = PluginRuntime.GetRequiredDouble(parameters, "endY");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var writeAlignment = CivilObjectUtils.GetRequiredObject<Alignment>(
        transaction, alignment.ObjectId, OpenMode.ForWrite);

      var entities = writeAlignment.Entities;
      entities.AddFixedLine(new Point3d(startX, startY, 0), new Point3d(endX, endY, 0));

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["operation"] = "add_tangent",
        ["entityIndex"] = entities.Count - 1,
        ["startX"] = startX,
        ["startY"] = startY,
        ["endX"] = endX,
        ["endY"] = endY,
        ["success"] = true,
      };
    });
  }

  // ─── alignmentAddCurve ────────────────────────────────────────────────────

  public static Task<object?> AddCurveAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var passThroughX = PluginRuntime.GetRequiredDouble(parameters, "passThroughX");
    var passThroughY = PluginRuntime.GetRequiredDouble(parameters, "passThroughY");
    var radius = PluginRuntime.GetRequiredDouble(parameters, "radius");

    throw new JsonRpcDispatchException(
      "CIVIL3D.API_ERROR",
      $"Cannot add the requested radius-{radius} curve at ({passThroughX}, {passThroughY}): Civil 3D 2026 requires an explicit clockwise direction or additional geometry. " +
      "The current tool schema does not provide enough information, so no curve was created.");
  }

  // ─── alignmentAddSpiral ───────────────────────────────────────────────────

  public static Task<object?> AddSpiralAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var spiralType = PluginRuntime.GetOptionalString(parameters, "spiralType") ?? "clothoid";
    var startX = PluginRuntime.GetRequiredDouble(parameters, "startX");
    var startY = PluginRuntime.GetRequiredDouble(parameters, "startY");
    var startRadius = PluginRuntime.GetRequiredDouble(parameters, "startRadius");
    var endRadius = PluginRuntime.GetRequiredDouble(parameters, "endRadius");
    var length = PluginRuntime.GetRequiredDouble(parameters, "length");

    throw new JsonRpcDispatchException(
      "CIVIL3D.API_ERROR",
      $"Cannot add {spiralType} spiral '{alignmentName}' from ({startX}, {startY}) with radii {startRadius}/{endRadius} and length {length}: " +
      "the Civil 3D 2026 AddFixedSpiral overloads require a previous entity id and additional geometric constraints not present in this tool schema. No spiral was created.");
  }

  // ─── alignmentDeleteEntity ────────────────────────────────────────────────

  public static Task<object?> DeleteEntityAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var entityIndex = (int)(PluginRuntime.GetRequiredDouble(parameters, "entityIndex"));

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var writeAlignment = CivilObjectUtils.GetRequiredObject<Alignment>(
        transaction, alignment.ObjectId, OpenMode.ForWrite);

      var entities = writeAlignment.Entities;
      var count = entities.Count;
      if (entityIndex < 0 || entityIndex >= count)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"Entity index {entityIndex} is out of range (alignment has {count} entities).");
      }

      entities.RemoveAt(entityIndex);

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["operation"] = "delete_entity",
        ["deletedEntityIndex"] = entityIndex,
        ["success"] = true,
      };
    });
  }

  // ─── alignmentSetStationEquation ─────────────────────────────────────────

  public static Task<object?> SetStationEquationAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var rawStation = PluginRuntime.GetRequiredDouble(parameters, "rawStation");
    var nominalStation = PluginRuntime.GetRequiredDouble(parameters, "nominalStation");
    var direction = PluginRuntime.GetOptionalString(parameters, "direction") ?? "increasing";
    // The type says whether stations grow after the equation, not how ahead compares to back.
    var equationType = direction.ToLowerInvariant() switch
    {
      "increasing" => StationEquationType.Increasing,
      "decreasing" => StationEquationType.Decreasing,
      _ => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"direction must be 'increasing' or 'decreasing' (got '{direction}')."),
    };

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var writeAlignment = CivilObjectUtils.GetRequiredObject<Alignment>(
        transaction, alignment.ObjectId, OpenMode.ForWrite);
      AlignmentProfileHelpers.EnsureStationOnAlignment(rawStation, alignment);

      writeAlignment.StationEquations.Add(rawStation, nominalStation, equationType);

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["rawStation"] = rawStation,
        ["nominalStation"] = nominalStation,
        ["direction"] = equationType == StationEquationType.Increasing ? "increasing" : "decreasing",
        ["stationEquations"] = AlignmentCommands.DescribeStationEquations(writeAlignment),
        ["success"] = true,
      };
    });
  }

  // ─── alignmentDeleteStationEquation ──────────────────────────────────────

  public static Task<object?> DeleteStationEquationAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var rawStation = PluginRuntime.GetRequiredDouble(parameters, "rawStation");
    var tolerance = PluginRuntime.GetOptionalDouble(parameters, "tolerance") ?? 0.01;

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var writeAlignment = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, alignment.ObjectId, OpenMode.ForWrite);
      var equations = writeAlignment.StationEquations;
      var index = -1;
      for (var i = 0; i < equations.Count; i++)
      {
        if (Math.Abs(equations[i].RawStationBack - rawStation) <= tolerance)
        {
          index = i;
          break;
        }
      }
      if (index < 0)
      {
        var existing = string.Join(", ", AlignmentCommands.DescribeStationEquations(writeAlignment).Select(e => e["rawStationBack"]));
        throw new JsonRpcDispatchException(
          "CIVIL3D.OBJECT_NOT_FOUND",
          $"No station equation at raw station {rawStation} (±{tolerance}) on '{alignment.Name}'. Existing raw stations: {(existing.Length > 0 ? existing : "none")}.");
      }
      var deletedRawStation = equations[index].RawStationBack;
      equations.Remove(index);

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["deletedRawStation"] = deletedRawStation,
        ["stationEquations"] = AlignmentCommands.DescribeStationEquations(writeAlignment),
        ["success"] = true,
      };
    });
  }

  // ─── alignmentEdit ────────────────────────────────────────────────────────

  public static Task<object?> EditAlignmentAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var newName = PluginRuntime.GetOptionalString(parameters, "newName");
    var style = PluginRuntime.GetOptionalString(parameters, "style");
    var labelSet = PluginRuntime.GetOptionalString(parameters, "labelSet");
    var layer = PluginRuntime.GetOptionalString(parameters, "layer");
    var startStation = PluginRuntime.GetOptionalDouble(parameters, "startStation");
    if (newName == null && style == null && labelSet == null && layer == null && !startStation.HasValue)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "edit needs at least one of newName, style, labelSet, layer or startStation.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var writeAlignment = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, alignment.ObjectId, OpenMode.ForWrite);
      var changed = new List<string>();

      if (!string.IsNullOrWhiteSpace(newName))
      {
        writeAlignment.Name = newName;
        changed.Add("name");
      }
      if (!string.IsNullOrWhiteSpace(style))
      {
        writeAlignment.StyleId = LookupUtils.GetAlignmentStyleId(civilDoc, transaction, style);
        changed.Add("style");
      }
      if (!string.IsNullOrWhiteSpace(labelSet))
      {
        writeAlignment.ImportLabelSet(LookupUtils.GetAlignmentLabelSetId(civilDoc, transaction, labelSet));
        changed.Add("labelSet");
      }
      if (!string.IsNullOrWhiteSpace(layer))
      {
        writeAlignment.LayerId = LookupUtils.GetLayerId(database, transaction, layer);
        changed.Add("layer");
      }
      if (startStation.HasValue)
      {
        writeAlignment.ReferencePointStation = startStation.Value;
        changed.Add("startStation");
      }

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = writeAlignment.Name,
        ["changed"] = changed,
        ["startStation"] = writeAlignment.StartingStation,
        ["endStation"] = writeAlignment.EndingStation,
        ["style"] = CivilObjectUtils.GetName(transaction.GetObject(writeAlignment.StyleId, OpenMode.ForRead)),
        ["layer"] = writeAlignment.Layer,
        ["success"] = true,
      };
    });
  }

  // ─── alignmentSetDesignSpeed ──────────────────────────────────────────────

  public static Task<object?> SetDesignSpeedAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var replace = PluginRuntime.GetOptionalBool(parameters, "replace") ?? false;
    if (PluginRuntime.GetParameter(parameters, "designSpeeds") is not JsonArray node || node.Count == 0)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "designSpeeds needs at least one {station, speed}.");
    var speeds = node.Select(item => item is JsonObject o
        ? (Station: PluginRuntime.GetRequiredDouble(o, "station"), Speed: PluginRuntime.GetRequiredDouble(o, "speed"))
        : throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Each design speed must be {station, speed}."))
      .ToList();
    if (speeds.Any(s => !(s.Speed > 0)))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Design speeds must be greater than 0.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var writeAlignment = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, alignment.ObjectId, OpenMode.ForWrite);
      foreach (var (station, _) in speeds)
        AlignmentProfileHelpers.EnsureStationOnAlignment(station, alignment);

      if (replace)
      {
        for (var i = writeAlignment.DesignSpeeds.Count - 1; i >= 0; i--)
          writeAlignment.DesignSpeeds.Remove(i);
      }
      foreach (var (station, speed) in speeds)
        writeAlignment.DesignSpeeds.Add(station, speed);

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["designSpeeds"] = AlignmentCommands.DescribeDesignSpeeds(writeAlignment),
        ["success"] = true,
      };
    });
  }

  // ─── alignmentGetStationOffset ────────────────────────────────────────────

  public static Task<object?> GetStationOffsetAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var x = PluginRuntime.GetRequiredDouble(parameters, "x");
    var y = PluginRuntime.GetRequiredDouble(parameters, "y");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      double station = 0;
      double offset = 0;
      alignment.StationOffset(x, y, ref station, ref offset);

      return new Dictionary<string, object?>
      {
        ["station"] = station,
        ["offset"] = offset,
        ["distanceFromAlignment"] = Math.Abs(offset),
        ["units"] = CivilObjectUtils.LinearUnits(database),
      };
    });
  }

  // ─── alignmentOffsetCreate ────────────────────────────────────────────────

  public static Task<object?> OffsetCreateAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var offsetName = PluginRuntime.GetRequiredString(parameters, "offsetName");
    var offset = PluginRuntime.GetRequiredDouble(parameters, "offset");
    var startStation = PluginRuntime.GetOptionalDouble(parameters, "startStation");
    var endStation = PluginRuntime.GetOptionalDouble(parameters, "endStation");
    if (startStation.HasValue != endStation.HasValue)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Pass both startStation and endStation, or neither for the full length.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var baseAlignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var layer = PluginRuntime.GetOptionalString(parameters, "layer");
      var labelSet = PluginRuntime.GetOptionalString(parameters, "labelSet");
      var styleId = LookupUtils.GetAlignmentStyleId(civilDoc, transaction, PluginRuntime.GetOptionalString(parameters, "style"));

      // Typed signatures verified in AeccDbMgd metadata; the old reflection probes used argument lists that do not exist.
      ObjectId offsetAlignmentId;
      if (startStation.HasValue)
      {
        AlignmentProfileHelpers.EnsureStationOnAlignment(startStation.Value, baseAlignment);
        AlignmentProfileHelpers.EnsureStationOnAlignment(endStation!.Value, baseAlignment);
        if (endStation.Value <= startStation.Value)
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "endStation must be greater than startStation.");
        offsetAlignmentId = Alignment.CreateOffsetAlignment(offsetName, baseAlignment.ObjectId, offset, styleId, startStation.Value, endStation.Value);
      }
      else
      {
        offsetAlignmentId = Alignment.CreateOffsetAlignment(offsetName, baseAlignment.ObjectId, offset, styleId);
      }

      var offsetAlignment = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, offsetAlignmentId, OpenMode.ForWrite);
      if (!string.IsNullOrWhiteSpace(layer))
        offsetAlignment.LayerId = LookupUtils.GetLayerId(database, transaction, layer);
      if (!string.IsNullOrWhiteSpace(labelSet))
        offsetAlignment.ImportLabelSet(LookupUtils.GetAlignmentLabelSetId(civilDoc, transaction, labelSet));

      return new Dictionary<string, object?>
      {
        ["baseAlignmentName"] = baseAlignment.Name,
        ["offsetName"] = offsetAlignment.Name,
        ["offset"] = offset,
        ["side"] = offset < 0 ? "left" : "right",
        ["startStation"] = offsetAlignment.StartingStation,
        ["endStation"] = offsetAlignment.EndingStation,
        ["handle"] = CivilObjectUtils.GetHandle(offsetAlignment),
        ["success"] = true,
      };
    });
  }

  // ─── alignmentWidenTransition ─────────────────────────────────────────────

  public static Task<object?> WidenTransitionAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var side = PluginRuntime.GetRequiredString(parameters, "side");
    var startStation = PluginRuntime.GetRequiredDouble(parameters, "startStation");
    var endStation = PluginRuntime.GetRequiredDouble(parameters, "endStation");
    var startOffset = PluginRuntime.GetRequiredDouble(parameters, "startOffset");
    var endOffset = PluginRuntime.GetRequiredDouble(parameters, "endOffset");
    var offsetName = PluginRuntime.GetOptionalString(parameters, "offsetName")
      ?? $"{alignmentName}_Widen_{side}";

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var baseAlignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);

      // Build a variable-offset alignment using AlignmentOffsetOptions if available,
      // or fall back to creating a simple offset and noting limitations.
      var layerId = LookupUtils.GetLayerId(database, transaction, null);
      var styleId = LookupUtils.GetAlignmentStyleId(civilDoc, transaction, null);
      var labelSetId = LookupUtils.GetAlignmentLabelSetId(civilDoc, transaction, null);
      var siteId = LookupUtils.GetSiteId(civilDoc, transaction, null);

      // Attempt variable offset via Alignment.CreateOffsetAlignment with OffsetOptions
      var offsetAlignmentId = TryCreateWidenTransition(
        civilDoc, transaction, database,
        baseAlignment, offsetName, side,
        startStation, endStation, startOffset, endOffset,
        siteId, layerId, styleId, labelSetId);

      var resultAlignment = CivilObjectUtils.GetRequiredObject<Alignment>(
        transaction, offsetAlignmentId, OpenMode.ForRead);

      return new Dictionary<string, object?>
      {
        ["baseAlignmentName"] = baseAlignment.Name,
        ["offsetName"] = resultAlignment.Name,
        ["side"] = side,
        ["startStation"] = startStation,
        ["endStation"] = endStation,
        ["startOffset"] = startOffset,
        ["endOffset"] = endOffset,
        ["handle"] = CivilObjectUtils.GetHandle(resultAlignment),
        ["success"] = true,
      };
    });
  }

  // ─── Private helpers ─────────────────────────────────────────────────────

  private static ObjectId TryCreateWidenTransition(
    Autodesk.Civil.ApplicationServices.CivilDocument civilDoc,
    Transaction transaction,
    Database database,
    Alignment baseAlignment,
    string offsetName,
    string side,
    double startStation,
    double endStation,
    double startOffset,
    double endOffset,
    ObjectId siteId,
    ObjectId layerId,
    ObjectId styleId,
    ObjectId labelSetId)
  {
    throw new JsonRpcDispatchException(
      "CIVIL3D.API_ERROR",
      "Civil 3D 2026 does not expose Alignment.CreateWideningAlignment in the managed API. No constant-offset substitute was created.");
  }
}
