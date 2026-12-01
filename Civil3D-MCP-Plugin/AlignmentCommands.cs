using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil.DatabaseServices;
using System.Text.Json.Nodes;

namespace Civil3DMcpPlugin;

public static class AlignmentCommands
{
  public static Task<object?> ListAlignmentsAsync()
  {
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignments = new List<Dictionary<string, object?>>();
      foreach (ObjectId objectId in civilDoc.GetAlignmentIds())
      {
        var alignment = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, objectId, OpenMode.ForRead);
        alignments.Add(ToAlignmentSummary(alignment));
      }

      return new Dictionary<string, object?>
      {
        ["alignments"] = alignments,
      };
    });
  }

  public static Task<object?> GetAlignmentAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, name);
      var entities = DescribeEntities(alignment);

      var dependentProfiles = alignment.GetProfileIds()
        .Cast<ObjectId>()
        .Select(id => CivilObjectUtils.GetRequiredObject<Profile>(transaction, id, OpenMode.ForRead).Name)
        .ToList();

      return new Dictionary<string, object?>
      {
        ["name"] = alignment.Name,
        ["handle"] = CivilObjectUtils.GetHandle(alignment),
        ["type"] = MapAlignmentType(CivilObjectUtils.GetStringProperty(alignment, "AlignmentType") ?? alignment.GetType().Name),
        ["style"] = CivilObjectUtils.GetName(transaction.GetObject(alignment.StyleId, OpenMode.ForRead)) ?? string.Empty,
        ["layer"] = alignment.Layer,
        ["length"] = alignment.Length,
        ["startStation"] = alignment.StartingStation,
        ["endStation"] = alignment.EndingStation,
        ["entityCount"] = entities.Count,
        ["entities"] = entities,
        ["dependentProfiles"] = dependentProfiles,
        ["dependentCorridors"] = AlignmentProfileHelpers.CorridorsUsing(civilDoc, transaction, alignment.ObjectId, null),
        ["stationEquations"] = DescribeStationEquations(alignment),
        ["designSpeeds"] = DescribeDesignSpeeds(alignment),
        ["isReference"] = CivilObjectUtils.GetPropertyValue<bool?>(alignment, "IsReferenceObject") ?? false,
      };
    });
  }

  // Typed reads: the old reflection path returned 0 lengths/stations in 2027 and lost the curve of SCS groups.
  private static List<Dictionary<string, object?>> DescribeEntities(Alignment alignment)
  {
    var entities = new List<Dictionary<string, object?>>();
    var index = 0;
    foreach (AlignmentEntity entity in alignment.Entities)
    {
      var subs = new List<AlignmentSubEntity>();
      for (var i = 0; i < entity.SubEntityCount; i++)
        subs.Add(entity[i]);

      var arc = subs.OfType<AlignmentSubEntityArc>().FirstOrDefault();
      var spirals = subs.OfType<AlignmentSubEntitySpiral>().ToList();
      var first = subs.FirstOrDefault();
      var last = subs.LastOrDefault();
      var item = new Dictionary<string, object?>
      {
        ["index"] = index++,
        ["entityId"] = entity.EntityId,
        ["type"] = MapAlignmentEntityType(entity.EntityType),
        ["entityType"] = entity.EntityType.ToString(),
        ["startStation"] = first != null ? Math.Round(first.StartStation, 4) : 0,
        ["endStation"] = last != null ? Math.Round(last.EndStation, 4) : 0,
        ["length"] = Math.Round(subs.Sum(s => s.Length), 4),
        ["start"] = first != null ? Point(first.StartPoint) : null,
        ["end"] = last != null ? Point(last.EndPoint) : null,
      };
      if (subs.Count == 1 && first is AlignmentSubEntityLine)
      {
        var angle = Math.Atan2(last!.EndPoint.Y - first.StartPoint.Y, last.EndPoint.X - first.StartPoint.X) * 180 / Math.PI;
        item["angleDegrees"] = Math.Round(angle, 6);
        item["azimuthDegrees"] = Math.Round(((90 - angle) % 360 + 360) % 360, 6);
      }
      if (arc != null)
      {
        item["radius"] = Math.Round(arc.Radius, 4);
        item["deltaDegrees"] = Math.Round(arc.Delta * 180 / Math.PI, 6);
        item["direction"] = arc.Clockwise ? "right" : "left";
        item["center"] = Point(arc.CenterPoint);
        item["piStation"] = Math.Round(arc.PIStation, 4);
        item["pi"] = Point(arc.PIPoint);
      }
      if (spirals.Count > 0)
        item["spiralLengths"] = spirals.Select(s => Math.Round(s.Length, 4)).ToList();
      entities.Add(item);
    }
    return entities;
  }

  private static Dictionary<string, object?> Point(Point2d point) => new()
  {
    ["x"] = Math.Round(point.X, 4),
    ["y"] = Math.Round(point.Y, 4),
  };

  public static List<Dictionary<string, object?>> DescribeStationEquations(Alignment alignment)
  {
    var result = new List<Dictionary<string, object?>>();
    for (var i = 0; i < alignment.StationEquations.Count; i++)
    {
      var equation = alignment.StationEquations[i];
      result.Add(new Dictionary<string, object?>
      {
        ["index"] = i,
        ["rawStationBack"] = Math.Round(equation.RawStationBack, 4),
        ["stationBack"] = Math.Round(equation.StationBack, 4),
        ["stationAhead"] = Math.Round(equation.StationAhead, 4),
        ["direction"] = equation.EquationType == StationEquationType.Increasing ? "increasing" : "decreasing",
      });
    }
    return result;
  }

  public static List<Dictionary<string, object?>> DescribeDesignSpeeds(Alignment alignment)
  {
    var result = new List<Dictionary<string, object?>>();
    for (var i = 0; i < alignment.DesignSpeeds.Count; i++)
    {
      var speed = alignment.DesignSpeeds[i];
      result.Add(new Dictionary<string, object?>
      {
        ["station"] = Math.Round(speed.Station, 4),
        ["speed"] = speed.Value,
      });
    }
    return result;
  }

  public static Task<object?> StationToPointAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var station = PluginRuntime.GetRequiredDouble(parameters, "station");
    var offset = PluginRuntime.GetOptionalDouble(parameters, "offset") ?? 0;

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, name);
      AlignmentProfileHelpers.EnsureStationOnAlignment(station, alignment);
      double x = 0;
      double y = 0;
      alignment.PointLocation(station, offset, ref x, ref y);

      return new Dictionary<string, object?>
      {
        ["x"] = x,
        ["y"] = y,
        ["station"] = station,
        ["offset"] = offset,
        ["units"] = CivilObjectUtils.LinearUnits(database),
      };
    });
  }

  public static Task<object?> SampleStationsAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var offset = PluginRuntime.GetOptionalDouble(parameters, "offset") ?? 0;
    var stationsNode = PluginRuntime.GetParameter(parameters, "stations") as JsonArray;
    if (stationsNode == null || stationsNode.Count == 0)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "alignmentSampleStations requires at least one station.");
    }
    if (stationsNode.Count > 200)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "alignmentSampleStations accepts at most 200 stations.");
    }

    var stations = stationsNode.Select(node =>
      node?.GetValue<double>()
      ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Every station must be numeric."))
      .ToArray();

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, name);
      var samples = new List<Dictionary<string, object?>>(stations.Length);

      foreach (var station in stations)
      {
        AlignmentProfileHelpers.EnsureStationOnAlignment(station, alignment);
        double x = 0;
        double y = 0;
        alignment.PointLocation(station, offset, ref x, ref y);
        samples.Add(new Dictionary<string, object?>
        {
          ["x"] = x,
          ["y"] = y,
          ["station"] = station,
        });
      }

      return new Dictionary<string, object?>
      {
        ["samples"] = samples,
        ["offset"] = offset,
        ["units"] = CivilObjectUtils.LinearUnits(database),
      };
    });
  }

  public static Task<object?> PointToStationAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var x = PluginRuntime.GetRequiredDouble(parameters, "x");
    var y = PluginRuntime.GetRequiredDouble(parameters, "y");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, name);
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

  private sealed record PiInput(double X, double Y, double? Radius, double? SpiralIn, double? SpiralOut);

  public static Task<object?> CreateAlignmentAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var polylineHandle = PluginRuntime.GetOptionalString(parameters, "polylineHandle");
    var pointsNode = PluginRuntime.GetParameter(parameters, "points") as JsonArray;
    if (string.IsNullOrWhiteSpace(polylineHandle) && (pointsNode == null || pointsNode.Count < 2))
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "createAlignment requires polylineHandle or at least two points.");
    }
    if (!string.IsNullOrWhiteSpace(polylineHandle) && pointsNode is { Count: > 0 })
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Pass polylineHandle or points, not both.");
    }

    var pis = pointsNode == null ? new List<PiInput>() : ReadPis(pointsNode);
    var withCurves = pis.Any(p => p.Radius.HasValue);
    if (withCurves)
      ValidateCurvesFit(pis);

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var layerId = LookupUtils.GetLayerId(database, transaction, PluginRuntime.GetOptionalString(parameters, "layer"));
      var styleId = LookupUtils.GetAlignmentStyleId(civilDoc, transaction, PluginRuntime.GetOptionalString(parameters, "style"));
      var labelSetId = LookupUtils.GetAlignmentLabelSetId(civilDoc, transaction, PluginRuntime.GetOptionalString(parameters, "labelSet"));
      var siteId = LookupUtils.GetSiteId(civilDoc, transaction, PluginRuntime.GetOptionalString(parameters, "site"));

      ObjectId alignmentId;
      string source;
      if (!string.IsNullOrWhiteSpace(polylineHandle))
      {
        var plineId = AlignmentProfileHelpers.ResolveHandle(database, polylineHandle);
        var polylineObject = transaction.GetObject(plineId, OpenMode.ForRead);
        if (polylineObject is not Polyline and not Polyline2d)
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Handle {polylineHandle} is a {polylineObject.GetType().Name}, not a 2D polyline.");
        var options = new PolylineOptions
        {
          AddCurvesBetweenTangents = PluginRuntime.GetOptionalBool(parameters, "addCurvesBetweenTangents") ?? false,
          EraseExistingEntities = false,
          PlineId = plineId,
        };
        alignmentId = Alignment.Create(civilDoc, options, name, siteId, layerId, styleId, labelSetId);
        source = "polyline";
      }
      else if (withCurves)
      {
        alignmentId = Alignment.Create(civilDoc, name, siteId, layerId, styleId, labelSetId);
        var built = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, alignmentId, OpenMode.ForWrite);
        BuildFromPis(built, pis);
        source = "pis";
      }
      else
      {
        var blockTable = CivilObjectUtils.GetRequiredObject<BlockTable>(transaction, database.BlockTableId, OpenMode.ForRead);
        var modelSpace = CivilObjectUtils.GetRequiredObject<BlockTableRecord>(transaction, blockTable[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

        using var polyline = new Polyline();
        for (var index = 0; index < pis.Count; index++)
          polyline.AddVertexAt(index, new Point2d(pis[index].X, pis[index].Y), 0, 0, 0);

        var polylineId = modelSpace.AppendEntity(polyline);
        transaction.AddNewlyCreatedDBObject(polyline, true);

        var polylineOptions = new PolylineOptions
        {
          AddCurvesBetweenTangents = true,
          EraseExistingEntities = true,
          PlineId = polylineId,
        };
        alignmentId = Alignment.Create(civilDoc, polylineOptions, name, siteId, layerId, styleId, labelSetId);
        source = "points_default_radius";
      }

      var alignment = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, alignmentId, OpenMode.ForRead);

      return new Dictionary<string, object?>
      {
        ["name"] = alignment.Name,
        ["handle"] = CivilObjectUtils.GetHandle(alignment),
        ["source"] = source,
        ["length"] = alignment.Length,
        ["entities"] = DescribeEntities(alignment),
        ["created"] = true,
      };
    });
  }

  private static List<PiInput> ReadPis(JsonArray pointsNode)
  {
    var pis = new List<PiInput>();
    foreach (var node in pointsNode)
    {
      if (node is not JsonObject point)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Each point must be an object with x and y.");
      pis.Add(new PiInput(
        PluginRuntime.GetRequiredDouble(point, "x"),
        PluginRuntime.GetRequiredDouble(point, "y"),
        PluginRuntime.GetOptionalDouble(point, "radius"),
        PluginRuntime.GetOptionalDouble(point, "spiralIn"),
        PluginRuntime.GetOptionalDouble(point, "spiralOut")));
    }
    for (var i = 0; i < pis.Count; i++)
    {
      var p = pis[i];
      var hasCurveData = p.Radius.HasValue || p.SpiralIn.HasValue || p.SpiralOut.HasValue;
      if (hasCurveData && (i == 0 || i == pis.Count - 1))
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Point {i} is the first or last point; radius/spirals only go on interior PIs.");
      if ((p.SpiralIn.HasValue || p.SpiralOut.HasValue) && !p.Radius.HasValue)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Point {i}: spiralIn/spiralOut need a radius.");
      if (p.Radius is <= 0 || p.SpiralIn is < 0 || p.SpiralOut is < 0)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Point {i}: radius must be > 0 and spiral lengths >= 0.");
      if (i > 0 && Math.Abs(p.X - pis[i - 1].X) < 1e-9 && Math.Abs(p.Y - pis[i - 1].Y) < 1e-9)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Points {i - 1} and {i} coincide.");
    }
    return pis;
  }

  // Simple-curve tangent T = R*tan(delta/2); each spiral adds about Ls/2 on its own side.
  // Checked before the transaction so the agent gets the offending PI and the room available.
  private static void ValidateCurvesFit(List<PiInput> pis)
  {
    var back = new double[pis.Count];
    var ahead = new double[pis.Count];
    for (var i = 1; i < pis.Count - 1; i++)
    {
      var p = pis[i];
      if (!p.Radius.HasValue)
        continue;
      var delta = DeflectionAngle(pis[i - 1], p, pis[i + 1]);
      if (delta < 1e-9)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Point {i} is collinear with its neighbours; a curve there has no deflection.");
      var spiralIn = p.SpiralIn ?? 0;
      var spiralOut = p.SpiralOut ?? 0;
      var spiralAngle = (spiralIn + spiralOut) / (2 * p.Radius.Value);
      if (spiralAngle >= delta)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"Point {i}: the spirals turn {ResponseShapes.FormatNumber(spiralAngle * 180 / Math.PI)} deg but the deflection is {ResponseShapes.FormatNumber(delta * 180 / Math.PI)} deg; shorten the spirals or raise the radius.");
      }
      var simple = p.Radius.Value * Math.Tan(delta / 2);
      back[i] = simple + spiralIn / 2;
      ahead[i] = simple + spiralOut / 2;
    }
    for (var i = 0; i < pis.Count - 1; i++)
    {
      var length = Math.Sqrt(Math.Pow(pis[i + 1].X - pis[i].X, 2) + Math.Pow(pis[i + 1].Y - pis[i].Y, 2));
      var used = ahead[i] + back[i + 1];
      if (used > length + 1e-6)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"Tangent between points {i} and {i + 1} is {ResponseShapes.FormatNumber(length)} long but the curves need {ResponseShapes.FormatNumber(used)} (T{i}={ResponseShapes.FormatNumber(ahead[i])}, T{i + 1}={ResponseShapes.FormatNumber(back[i + 1])}). Reduce the radius or spirals.");
      }
    }
  }

  private static double DeflectionAngle(PiInput a, PiInput b, PiInput c)
  {
    var h1 = Math.Atan2(b.Y - a.Y, b.X - a.X);
    var h2 = Math.Atan2(c.Y - b.Y, c.X - b.X);
    var delta = Math.Abs(h2 - h1);
    return delta > Math.PI ? 2 * Math.PI - delta : delta;
  }

  private static void BuildFromPis(Alignment alignment, List<PiInput> pis)
  {
    var lineIds = new List<int>();
    for (var i = 0; i < pis.Count - 1; i++)
    {
      var start = new Point3d(pis[i].X, pis[i].Y, 0);
      var end = new Point3d(pis[i + 1].X, pis[i + 1].Y, 0);
      lineIds.Add(alignment.Entities.AddFixedLine(start, end).EntityId);
    }

    for (var i = 1; i < pis.Count - 1; i++)
    {
      var p = pis[i];
      if (!p.Radius.HasValue)
        continue;
      try
      {
        if ((p.SpiralIn ?? 0) > 0 || (p.SpiralOut ?? 0) > 0)
        {
          alignment.Entities.AddFreeSCS(lineIds[i - 1], lineIds[i], p.SpiralIn ?? 0, p.SpiralOut ?? 0,
            SpiralParamType.Length, p.Radius.Value, false, Autodesk.Civil.SpiralType.Clothoid);
        }
        else
        {
          alignment.Entities.AddFreeCurve(lineIds[i - 1], lineIds[i], p.Radius.Value, CurveParamType.Radius, false, CurveType.Compound);
        }
      }
      catch (Autodesk.AutoCAD.Runtime.Exception exception)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"Civil 3D rejected the curve at point {i} (R={p.Radius}): {exception.Message}. The transaction was not committed.");
      }
    }
  }

  public static Task<object?> DeleteAlignmentAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var force = PluginRuntime.GetOptionalBool(parameters, "force") ?? false;
    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, name);
      var corridors = AlignmentProfileHelpers.CorridorsUsing(civilDoc, transaction, alignment.ObjectId, null);
      if (corridors.Count > 0 && !force)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"Alignment '{alignment.Name}' is a baseline of corridor(s) {string.Join(", ", corridors)}; deleting it breaks them. Pass force: true to delete anyway.");
      }
      var writeAlignment = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, alignment.ObjectId, OpenMode.ForWrite);
      writeAlignment.Erase();

      return new Dictionary<string, object?>
      {
        ["name"] = name,
        ["deleted"] = true,
      };
    });
  }

  private static Dictionary<string, object?> ToAlignmentSummary(Alignment alignment)
  {
    return new Dictionary<string, object?>
    {
      ["name"] = alignment.Name,
      ["handle"] = CivilObjectUtils.GetHandle(alignment),
      ["type"] = MapAlignmentType(CivilObjectUtils.GetStringProperty(alignment, "AlignmentType") ?? alignment.GetType().Name),
      ["length"] = alignment.Length,
      ["startStation"] = alignment.StartingStation,
      ["endStation"] = alignment.EndingStation,
      ["site"] = CivilObjectUtils.GetStringProperty(alignment, "SiteName"),
      ["profileCount"] = alignment.GetProfileIds().Count,
      ["isReference"] = CivilObjectUtils.GetPropertyValue<bool?>(alignment, "IsReferenceObject") ?? false,
    };
  }

  private static string MapAlignmentType(string? value)
  {
    var text = value?.ToLowerInvariant() ?? string.Empty;
    if (text.Contains("offset"))
    {
      return "offset";
    }

    if (text.Contains("rail"))
    {
      return "rail";
    }

    if (text.Contains("curb"))
    {
      return "curb_return";
    }

    return "centerline";
  }

  private static string MapAlignmentEntityType(AlignmentEntityType type) => type switch
  {
    AlignmentEntityType.Line => "line",
    AlignmentEntityType.Arc => "arc",
    AlignmentEntityType.Spiral or AlignmentEntityType.SpiralSpiral => "spiral",
    AlignmentEntityType.SpiralLine or AlignmentEntityType.LineSpiral or AlignmentEntityType.SpiralLineSpiral => "spiral",
    _ => "spiral_curve",
  };
}
