using System.Text.Json.Nodes;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil;
using Autodesk.Civil.DatabaseServices;
using Autodesk.Civil.DatabaseServices.Styles;
using CivilSurface = Autodesk.Civil.DatabaseServices.Surface;

namespace Civil3DMcpPlugin;

public static partial class SurfaceCommands
{
  // Keeps sample_elevations responses small enough for the MCP client.
  private const int MaxSampleCount = 5000;

  public static Task<object?> ListSurfacesAsync()
  {
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surfaces = civilDoc.GetSurfaceIds()
        .Cast<ObjectId>()
        .Select(id => CivilObjectUtils.GetRequiredObject<CivilSurface>(transaction, id, OpenMode.ForRead))
        .Select(surface => new Dictionary<string, object?>
        {
          ["name"] = surface.Name,
          ["handle"] = CivilObjectUtils.GetHandle(surface),
          ["type"] = MapSurfaceType(surface),
          ["isReference"] = surface.IsReferenceObject,
          ["sourcePath"] = CivilObjectUtils.GetStringProperty(surface, "ReferencePath"),
        })
        .ToList();

      return new Dictionary<string, object?>
      {
        ["surfaces"] = surfaces,
      };
    });
  }

  public static Task<object?> GetSurfaceAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, name, OpenMode.ForRead);
      var generalProperties = surface.GetGeneralProperties();
      var terrainProperties = GetTerrainProperties(surface);
      var extents = surface.GeometricExtents;

      return new Dictionary<string, object?>
      {
        ["name"] = surface.Name,
        ["handle"] = CivilObjectUtils.GetHandle(surface),
        ["type"] = MapSurfaceType(surface),
        ["style"] = CivilObjectUtils.GetName(transaction.GetObject(surface.StyleId, OpenMode.ForRead)) ?? string.Empty,
        ["layer"] = surface.Layer,
        ["statistics"] = new Dictionary<string, object?>
        {
          ["minimumElevation"] = generalProperties.MinimumElevation,
          ["maximumElevation"] = generalProperties.MaximumElevation,
          ["meanElevation"] = generalProperties.MeanElevation,
          ["area2d"] = terrainProperties?.SurfaceArea2D,
          ["area3d"] = terrainProperties?.SurfaceArea3D,
          ["numberOfPoints"] = generalProperties.NumberOfPoints,
          ["numberOfTriangles"] = GetTriangleCount(surface),
        },
        ["boundingBox"] = new Dictionary<string, object?>
        {
          ["minX"] = extents.MinPoint.X,
          ["minY"] = extents.MinPoint.Y,
          ["maxX"] = extents.MaxPoint.X,
          ["maxY"] = extents.MaxPoint.Y,
        },
        ["units"] = CivilObjectUtils.LinearUnits(database),
        ["isReference"] = surface.IsReferenceObject,
      };
    });
  }

  public static Task<object?> GetSurfaceElevationAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var x = PluginRuntime.GetRequiredDouble(parameters, "x");
    var y = PluginRuntime.GetRequiredDouble(parameters, "y");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, name, OpenMode.ForRead);
      var elevation = InvokeSurfaceElevation(surface, x, y);
      return new Dictionary<string, object?>
      {
        ["elevation"] = elevation,
        ["units"] = CivilObjectUtils.LinearUnits(database),
        ["surfaceName"] = surface.Name,
      };
    });
  }

  public static Task<object?> GetSurfaceElevationsAlongAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var pointsNode = PluginRuntime.GetParameter(parameters, "points") as JsonArray;
    if (pointsNode == null || pointsNode.Count == 0)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "getSurfaceElevationsAlong requires 'points'.");
    }

    var stepDistance = PluginRuntime.GetOptionalDouble(parameters, "stepDistance");
    if (stepDistance is <= 0)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "getSurfaceElevationsAlong requires a positive stepDistance.");
    }

    var vertices = pointsNode.OfType<JsonObject>()
      .Select(point => (X: point["x"]!.GetValue<double>(), Y: point["y"]!.GetValue<double>()))
      .ToList();
    if (stepDistance is double requestedStep)
    {
      var totalLength = 0d;
      for (var i = 1; i < vertices.Count; i++)
      {
        totalLength += Math.Sqrt(Math.Pow(vertices[i].X - vertices[i - 1].X, 2) + Math.Pow(vertices[i].Y - vertices[i - 1].Y, 2));
      }
      var estimated = totalLength / requestedStep + vertices.Count;
      if (estimated > MaxSampleCount)
      {
        var minimumStep = totalLength / Math.Max(1, MaxSampleCount - vertices.Count);
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"stepDistance={ResponseShapes.FormatNumber(requestedStep)} over {ResponseShapes.FormatNumber(totalLength)} would sample about {estimated:F0} points (limit {MaxSampleCount}). Use stepDistance >= {ResponseShapes.FormatNumber(Math.Ceiling(minimumStep * 1000) / 1000)}.");
      }
    }
    var stations = new List<(double X, double Y, double Station)>();
    var station = 0d;
    for (var i = 0; i < vertices.Count; i++)
    {
      if (i == 0)
      {
        stations.Add((vertices[0].X, vertices[0].Y, 0d));
        continue;
      }

      var (x0, y0) = vertices[i - 1];
      var (x1, y1) = vertices[i];
      var length = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
      if (stepDistance is double step && length > step)
      {
        for (var d = step; d < length - 1e-9; d += step)
        {
          var t = d / length;
          stations.Add((x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, station + d));
        }
      }

      station += length;
      stations.Add((x1, y1, station));
    }

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, name, OpenMode.ForRead);
      var samples = new List<Dictionary<string, object?>>();
      foreach (var (x, y, distance) in stations)
      {
        double? elevation;
        try
        {
          elevation = InvokeSurfaceElevation(surface, x, y);
        }
        catch
        {
          elevation = null;
        }

        samples.Add(new Dictionary<string, object?>
        {
          ["x"] = x,
          ["y"] = y,
          ["station"] = distance,
          ["elevation"] = elevation,
        });
      }

      return new Dictionary<string, object?>
      {
        ["surfaceName"] = surface.Name,
        ["samples"] = samples,
        ["units"] = CivilObjectUtils.LinearUnits(database),
      };
    });
  }

  public static Task<object?> GetSurfaceStatisticsAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var analysisType = PluginRuntime.GetOptionalString(parameters, "analysisType");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, name, OpenMode.ForRead);
      var generalProperties = surface.GetGeneralProperties();
      var terrainProperties = GetTerrainProperties(surface);
      return new Dictionary<string, object?>
      {
        ["surfaceName"] = surface.Name,
        ["analysisType"] = analysisType,
        ["minimumElevation"] = generalProperties.MinimumElevation,
        ["maximumElevation"] = generalProperties.MaximumElevation,
        ["meanElevation"] = generalProperties.MeanElevation,
        ["area2d"] = terrainProperties?.SurfaceArea2D,
        ["area3d"] = terrainProperties?.SurfaceArea3D,
        ["numberOfPoints"] = generalProperties.NumberOfPoints,
        ["numberOfTriangles"] = GetTriangleCount(surface),
      };
    });
  }

  public static Task<object?> CreateSurfaceAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      EnsureSurfaceNameAvailable(civilDoc, transaction, name);
      var styleId = LookupUtils.GetSurfaceStyleId(civilDoc, transaction, PluginRuntime.GetOptionalString(parameters, "style"));
      var surfaceId = CreateTinSurface(name, styleId);
      var surface = CivilObjectUtils.GetRequiredObject<CivilSurface>(transaction, surfaceId, OpenMode.ForWrite);
      ApplySurfaceLayer(surface, PluginRuntime.GetOptionalString(parameters, "layer"), civilDoc, database, transaction);

      var description = PluginRuntime.GetOptionalString(parameters, "description");
      if (!string.IsNullOrWhiteSpace(description))
      {
        surface.Description = description;
      }

      return new Dictionary<string, object?>
      {
        ["name"] = surface.Name,
        ["handle"] = CivilObjectUtils.GetHandle(surface),
        ["created"] = true,
      };
    });
  }

  public static Task<object?> DeleteSurfaceAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = FindSurfaceForWrite(civilDoc, transaction, name, allowReference: true);
      surface.Erase();
      return new Dictionary<string, object?>
      {
        ["name"] = name,
        ["deleted"] = true,
      };
    });
  }

  public static Task<object?> AddSurfacePointsAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var description = PluginRuntime.GetOptionalString(parameters, "description");
    var points = ParseRequiredPoint3dArray(parameters, "points", "addSurfacePoints requires at least one point.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = FindSurfaceForWrite(civilDoc, transaction, name);
      if (surface is not TinSurface tinSurface)
      {
        throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"Adding TIN vertices is not supported for surface type '{surface.GetType().Name}'.");
      }
      tinSurface.AddVertices(points);

      SetSurfaceDescription(surface, description);
      RebuildSurfaceIfAvailable(surface);

      return new Dictionary<string, object?>
      {
        ["surfaceName"] = surface.Name,
        ["pointsAdded"] = points.Count,
        ["description"] = surface.Description,
      };
    });
  }

  public static Task<object?> AddSurfaceBreaklineAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var description = PluginRuntime.GetOptionalString(parameters, "description");
    var breaklineType = (PluginRuntime.GetOptionalString(parameters, "breaklineType") ?? "standard").Trim().ToLowerInvariant();
    if (breaklineType is not ("standard" or "proximity" or "non_destructive"))
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"Breakline type '{breaklineType}' is not supported. Use 'standard', 'proximity' or 'non_destructive' (wall breaklines are not exposed).");
    }

    var midOrdinate = PluginRuntime.GetOptionalDouble(parameters, "midOrdinateDistance") ?? 1.0;
    var handles = ParseOptionalHandles(parameters, "entityHandles");
    var points = handles == null
      ? ParseRequiredPoint3dArray(parameters, "points", "addSurfaceBreakline requires 'points' (at least two) or 'entityHandles'.")
      : null;
    if (points != null && points.Count < 2)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "addSurfaceBreakline requires at least two points.");
    }

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = FindSurfaceForWrite(civilDoc, transaction, name);
      if (surface is not TinSurface tinSurface)
      {
        throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"Breaklines can only be added to TIN surfaces, not '{surface.GetType().Name}'.");
      }

      var entityIds = handles == null ? null : ResolveEntityIds(database, transaction, handles);
      var definition = tinSurface.BreaklinesDefinition;
      SurfaceOperationAddBreakline operation;
      if (entityIds == null)
      {
        operation = breaklineType switch
        {
          "standard" => definition.AddStandardBreaklines(points!, midOrdinate, 0.0, 0.0, 0.0),
          "proximity" => definition.AddProximityBreaklines(points!, midOrdinate),
          _ => definition.AddNonDestructiveBreaklines(points!, midOrdinate),
        };
      }
      else
      {
        operation = breaklineType switch
        {
          "standard" => definition.AddStandardBreaklines(entityIds, midOrdinate, 0.0, 0.0, 0.0),
          "proximity" => definition.AddProximityBreaklines(entityIds, midOrdinate),
          _ => definition.AddNonDestructiveBreaklines(entityIds, midOrdinate),
        };
      }

      if (!string.IsNullOrWhiteSpace(description))
      {
        operation.Description = description;
      }

      RebuildSurfaceIfAvailable(surface);

      return new Dictionary<string, object?>
      {
        ["surfaceName"] = surface.Name,
        ["breaklineType"] = breaklineType,
        ["source"] = entityIds == null ? "points" : "entities",
        ["vertexCount"] = points?.Count,
        ["entityCount"] = entityIds?.Count,
        ["breaklinesAdded"] = operation.Count,
        ["description"] = operation.Description,
        ["numberOfTriangles"] = GetTriangleCount(surface),
      };
    });
  }

  public static Task<object?> AddSurfaceBoundaryAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var boundaryType = PluginRuntime.GetOptionalString(parameters, "boundaryType") ?? "outer";
    var boundaryName = PluginRuntime.GetOptionalString(parameters, "boundaryName");
    var nonDestructive = PluginRuntime.GetOptionalBool(parameters, "nonDestructive") ?? true;
    var midOrdinate = PluginRuntime.GetOptionalDouble(parameters, "midOrdinateDistance") ?? 1.0;
    var handles = ParseOptionalHandles(parameters, "entityHandles");
    var points = handles == null
      ? ParseRequiredPoint2dArray(parameters, "points", "addSurfaceBoundary requires 'points' (at least three) or 'entityHandles'.")
      : null;
    if (points != null && points.Count < 3)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "addSurfaceBoundary requires at least three points.");
    }

    var resolvedType = ResolveBoundaryType(boundaryType);

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = FindSurfaceForWrite(civilDoc, transaction, name);
      var entityIds = handles == null ? null : ResolveEntityIds(database, transaction, handles);
      var operation = entityIds == null
        ? surface.BoundariesDefinition.AddBoundaries(points!, midOrdinate, resolvedType, nonDestructive)
        : surface.BoundariesDefinition.AddBoundaries(entityIds, midOrdinate, resolvedType, nonDestructive);
      if (!string.IsNullOrWhiteSpace(boundaryName))
      {
        operation.Name = boundaryName;
      }

      RebuildSurfaceIfAvailable(surface);

      return new Dictionary<string, object?>
      {
        ["surfaceName"] = surface.Name,
        ["boundaryType"] = boundaryType,
        ["boundaryName"] = operation.Name,
        ["boundaryIndex"] = surface.BoundariesDefinition.Count - 1,
        ["source"] = entityIds == null ? "points" : "entities",
        ["vertexCount"] = points?.Count,
        ["entityCount"] = entityIds?.Count,
        ["nonDestructive"] = nonDestructive,
        ["numberOfTriangles"] = GetTriangleCount(surface),
      };
    });
  }

  public static Task<object?> ExtractSurfaceContoursAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var minorInterval = PluginRuntime.GetRequiredDouble(parameters, "minorInterval");
    var majorInterval = PluginRuntime.GetRequiredDouble(parameters, "majorInterval");
    var layer = PluginRuntime.GetOptionalString(parameters, "layer");
    var majorLayer = PluginRuntime.GetOptionalString(parameters, "majorLayer");
    var includeHandles = PluginRuntime.GetOptionalBool(parameters, "includeHandles") ?? false;
    ValidateContourIntervals(minorInterval, majorInterval);

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, name, OpenMode.ForRead);
      // One extraction at the minor interval already contains the major elevations; a second
      // extraction at the major interval would duplicate every major contour.
      var extracted = ExtractContourEntities(surface, minorInterval);
      var majorCount = 0;
      double? minElevation = null;
      double? maxElevation = null;
      var handles = new List<string>();
      foreach (var objectId in extracted)
      {
        var entity = CivilObjectUtils.GetRequiredObject<Autodesk.AutoCAD.DatabaseServices.Entity>(transaction, objectId, OpenMode.ForWrite);
        double? elevation = entity is Curve curve ? curve.StartPoint.Z : null;
        var isMajor = elevation is double z && IsMultipleOf(z, majorInterval);
        if (isMajor)
        {
          majorCount++;
        }

        if (elevation is double value)
        {
          minElevation = minElevation is double currentMin ? Math.Min(currentMin, value) : value;
          maxElevation = maxElevation is double currentMax ? Math.Max(currentMax, value) : value;
        }

        var targetLayer = isMajor && !string.IsNullOrWhiteSpace(majorLayer) ? majorLayer : layer;
        if (!string.IsNullOrWhiteSpace(targetLayer))
        {
          CivilObjectUtils.TrySetLayer(entity, targetLayer, database, transaction);
        }

        if (includeHandles)
        {
          handles.Add(CivilObjectUtils.GetHandle(entity));
        }
      }

      return new Dictionary<string, object?>
      {
        ["surfaceName"] = surface.Name,
        ["minorInterval"] = minorInterval,
        ["majorInterval"] = majorInterval,
        ["contourCount"] = extracted.Count,
        ["majorContourCount"] = majorCount,
        ["minorContourCount"] = extracted.Count - majorCount,
        ["minimumElevation"] = minElevation,
        ["maximumElevation"] = maxElevation,
        ["layer"] = layer,
        ["majorLayer"] = majorLayer ?? layer,
        ["handles"] = includeHandles ? handles : null,
      };
    });
  }

  public static Task<object?> ComputeSurfaceVolumeAsync(JsonObject? parameters)
  {
    var baseSurfaceName = PluginRuntime.GetRequiredString(parameters, "baseSurface");
    var comparisonSurfaceName = PluginRuntime.GetRequiredString(parameters, "comparisonSurface");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var baseSurface = FindVolumeInputSurface(civilDoc, transaction, baseSurfaceName);
      var comparisonSurface = FindVolumeInputSurface(civilDoc, transaction, comparisonSurfaceName);
      var volumeProperties = GetVolumeProperties(civilDoc, transaction, baseSurface, comparisonSurface);

      return new Dictionary<string, object?>
      {
        ["cutVolume"] = volumeProperties.UnadjustedCutVolume,
        ["fillVolume"] = volumeProperties.UnadjustedFillVolume,
        ["netVolume"] = volumeProperties.UnadjustedNetVolume,
        ["cutArea"] = null,
        ["fillArea"] = null,
        ["units"] = new Dictionary<string, object?>
        {
          ["volume"] = $"{CivilObjectUtils.LinearUnits(database)}^3",
          ["area"] = $"{CivilObjectUtils.LinearUnits(database)}^2",
        },
      };
    });
  }

  // ─── New analysis methods ───────────────────────────────────────────────

  public static Task<object?> CalculateSurfaceVolumeAsync(JsonObject? parameters)
  {
    var baseSurfaceName = PluginRuntime.GetRequiredString(parameters, "baseSurface");
    var comparisonSurfaceName = PluginRuntime.GetRequiredString(parameters, "comparisonSurface");
    var method = PluginRuntime.GetOptionalString(parameters, "method") ?? "tin_volume";
    if (!string.Equals(method, "tin_volume", StringComparison.OrdinalIgnoreCase))
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Volume method '{method}' is not implemented; only 'tin_volume' is.");
    }

    var cutFactor = ParseOptionalPositive(parameters, "cutFactor");
    var fillFactor = ParseOptionalPositive(parameters, "fillFactor");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var baseSurface = FindVolumeInputSurface(civilDoc, transaction, baseSurfaceName);
      var comparisonSurface = FindVolumeInputSurface(civilDoc, transaction, comparisonSurfaceName);
      var volumeProperties = GetVolumeProperties(civilDoc, transaction, baseSurface, comparisonSurface, cutFactor, fillFactor);
      var units = CivilObjectUtils.LinearUnits(database);

      return new Dictionary<string, object?>
      {
        ["baseSurface"] = baseSurfaceName,
        ["comparisonSurface"] = comparisonSurfaceName,
        ["cutVolume"] = volumeProperties.UnadjustedCutVolume,
        ["fillVolume"] = volumeProperties.UnadjustedFillVolume,
        ["netVolume"] = volumeProperties.UnadjustedNetVolume,
        ["cutArea"] = null,
        ["fillArea"] = null,
        ["method"] = "tin_volume",
        ["cutFactor"] = volumeProperties.CutFactor,
        ["fillFactor"] = volumeProperties.FillFactor,
        ["adjustedCutVolume"] = volumeProperties.AdjustedCutVolume,
        ["adjustedFillVolume"] = volumeProperties.AdjustedFillVolume,
        ["adjustedNetVolume"] = volumeProperties.AdjustedNetVolume,
        ["units"] = new Dictionary<string, object?>
        {
          ["volume"] = $"{units}^3",
          ["area"] = $"{units}^2",
        },
      };
    });
  }

  public static Task<object?> GetSurfaceVolumeReportAsync(JsonObject? parameters)
  {
    var baseSurfaceName = PluginRuntime.GetRequiredString(parameters, "baseSurface");
    var comparisonSurfaceName = PluginRuntime.GetRequiredString(parameters, "comparisonSurface");
    var format = PluginRuntime.GetOptionalString(parameters, "format") ?? "summary";

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var baseSurface = FindVolumeInputSurface(civilDoc, transaction, baseSurfaceName);
      var comparisonSurface = FindVolumeInputSurface(civilDoc, transaction, comparisonSurfaceName);
      var volumeProperties = GetVolumeProperties(civilDoc, transaction, baseSurface, comparisonSurface);
      var units = CivilObjectUtils.LinearUnits(database);

      var cut = volumeProperties.UnadjustedCutVolume;
      var fill = volumeProperties.UnadjustedFillVolume;
      var net = volumeProperties.UnadjustedNetVolume;

      var lines = new List<string>
      {
        $"Surface Volume Report",
        $"====================",
        $"Base Surface:       {baseSurfaceName}",
        $"Comparison Surface: {comparisonSurfaceName}",
        $"",
        $"Cut Volume:  {cut:F3} {units}^3",
        $"Fill Volume: {fill:F3} {units}^3",
        $"Net Volume:  {net:F3} {units}^3",
        $"",
        "Cut and fill areas are not exposed by VolumeSurfaceProperties.",
      };

      if (format == "detailed")
      {
        lines.Add($"");
        // Civil 3D's net volume is fill - cut: negative means surplus cut.
        lines.Add(net == 0
          ? "Net Balance: cut and fill are balanced"
          : $"Net Balance: {(net < 0 ? "Cut exceeds fill" : "Fill exceeds cut")} by {Math.Abs(net):F3} {units}^3");
        lines.Add($"Cut/Fill Ratio: {(fill > 0 ? (cut / fill).ToString("F3") : "N/A")}");
      }

      return new Dictionary<string, object?>
      {
        ["baseSurface"] = baseSurfaceName,
        ["comparisonSurface"] = comparisonSurfaceName,
        ["format"] = format,
        ["report"] = string.Join("\n", lines),
        ["volumes"] = new Dictionary<string, object?>
        {
          ["cut"] = cut,
          ["fill"] = fill,
          ["net"] = net,
        },
        ["areas"] = new Dictionary<string, object?>
        {
          ["cut"] = null,
          ["fill"] = null,
        },
        ["units"] = new Dictionary<string, object?>
        {
          ["volume"] = $"{units}^3",
          ["area"] = $"{units}^2",
        },
      };
    });
  }

  public static Task<object?> CalculateSurfaceVolumeByRegionAsync(JsonObject? parameters)
  {
    var baseSurfaceName = PluginRuntime.GetRequiredString(parameters, "baseSurface");
    var comparisonSurfaceName = PluginRuntime.GetRequiredString(parameters, "comparisonSurface");
    var boundary = ParseRequiredPoint2dArray(parameters, "boundary", "calculateSurfaceVolumeByRegion requires at least 3 boundary points.");
    if (boundary.Count < 3)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "calculateSurfaceVolumeByRegion requires at least 3 boundary points.");
    }

    var polygon = new Point3dCollection();
    foreach (Point2d point in boundary)
    {
      polygon.Add(new Point3d(point.X, point.Y, 0.0));
    }

    if (!boundary[0].IsEqualTo(boundary[boundary.Count - 1]))
    {
      polygon.Add(new Point3d(boundary[0].X, boundary[0].Y, 0.0));
    }

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var baseSurface = FindVolumeInputSurface(civilDoc, transaction, baseSurfaceName);
      var comparisonSurface = FindVolumeInputSurface(civilDoc, transaction, comparisonSurfaceName);
      var units = CivilObjectUtils.LinearUnits(database);
      // Exact TIN-volume result clipped to the polygon, computed by Civil 3D on a temporary volume
      // surface (discarded with the read transaction).
      var volumeSurface = CreateTemporaryTinVolumeSurface(transaction, baseSurface, comparisonSurface);
      var bounded = volumeSurface.GetBoundedVolumes(polygon);

      return new Dictionary<string, object?>
      {
        ["baseSurface"] = baseSurfaceName,
        ["comparisonSurface"] = comparisonSurfaceName,
        ["cutVolume"] = bounded.Cut,
        ["fillVolume"] = bounded.Fill,
        ["netVolume"] = bounded.Net,
        ["cutArea"] = null,
        ["fillArea"] = null,
        ["method"] = "tin_volume_bounded",
        ["regionBoundaryPointCount"] = boundary.Count,
        ["units"] = new Dictionary<string, object?>
        {
          ["volume"] = $"{units}^3",
          ["area"] = $"{units}^2",
        },
      };
    });
  }

  public static Task<object?> AnalyzeSurfaceSlopeAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, name, OpenMode.ForRead);
      var analysisData = surface.Analysis.GetSlopeData();
      if (analysisData.Length == 0)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.API_ERROR",
          $"Surface '{name}' has no stored slope analysis. Generate slope ranges on the Surface Properties Analysis tab, then retry.");
      }

      var slopeBands = analysisData.Select((range, index) => new Dictionary<string, object?>
      {
        ["rangeIndex"] = index,
        ["minPercent"] = range.MinimumSlope * 100.0,
        ["maxPercent"] = range.MaximumSlope * 100.0,
        ["color"] = range.Scheme.ColorName,
      }).ToList();

      return new Dictionary<string, object?>
      {
        ["surfaceName"] = name,
        ["analysisType"] = "slope",
        ["numRanges"] = slopeBands.Count,
        ["slopeBands"] = slopeBands,
        ["units"] = new Dictionary<string, object?>
        {
          ["slope"] = "percent",
        },
        ["note"] = "These are the exact slope ranges stored by Civil 3D. The managed API does not report area or percent-of-surface for each range.",
      };
    });
  }

  public static Task<object?> AnalyzeSurfaceElevationAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, name, OpenMode.ForRead);
      var generalProperties = surface.GetGeneralProperties();
      var units = CivilObjectUtils.LinearUnits(database);
      var analysisData = surface.Analysis.GetElevationData();
      if (analysisData.Length == 0)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.API_ERROR",
          $"Surface '{name}' has no stored elevation analysis. Generate elevation ranges on the Surface Properties Analysis tab, then retry.");
      }

      var elevBands = analysisData.Select((range, index) => new Dictionary<string, object?>
      {
        ["rangeIndex"] = index,
        ["minElevation"] = range.MinimumElevation,
        ["maxElevation"] = range.MaximumElevation,
        ["color"] = range.Scheme.ColorName,
      }).ToList();

      return new Dictionary<string, object?>
      {
        ["surfaceName"] = name,
        ["analysisType"] = "elevation",
        ["numRanges"] = elevBands.Count,
        ["overallMin"] = generalProperties.MinimumElevation,
        ["overallMax"] = generalProperties.MaximumElevation,
        ["elevationBands"] = elevBands,
        ["units"] = new Dictionary<string, object?>
        {
          ["elevation"] = units,
        },
        ["note"] = "These are the exact elevation ranges stored by Civil 3D. The managed API does not report area or percent-of-surface for each range.",
      };
    });
  }

  public static Task<object?> AnalyzeSurfaceDirectionsAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, name, OpenMode.ForRead);
      var analysisData = surface.Analysis.GetDirectionData();
      if (analysisData.Length == 0)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.API_ERROR",
          $"Surface '{name}' has no stored direction analysis. Generate direction ranges on the Surface Properties Analysis tab, then retry.");
      }

      var directionBands = analysisData.Select((band, index) => new Dictionary<string, object?>
      {
        ["sectorIndex"] = index,
        ["startAngle"] = band.MinimumDirection * 180.0 / Math.PI,
        ["endAngle"] = band.MaximumDirection * 180.0 / Math.PI,
        ["color"] = band.Scheme.ColorName,
      }).ToList();

      return new Dictionary<string, object?>
      {
        ["surfaceName"] = name,
        ["analysisType"] = "directions",
        ["numSectors"] = directionBands.Count,
        ["directionBands"] = directionBands,
        ["units"] = new Dictionary<string, object?>
        {
          ["angle"] = "degrees",
        },
        ["note"] = "These are the exact direction ranges stored by Civil 3D. The managed API does not report area or percent-of-surface for each range.",
      };
    });
  }

  public static Task<object?> AddSurfaceWatershedsAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");

    // Verified in AeccDbMgd metadata (2026): SurfaceAnalysisWatershedDataCollection has no constructor
    // or Add, and nothing on Surface/SurfaceAnalysis computes watersheds; only reading existing ones.
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, name, OpenMode.ForRead);
      var existing = surface.Analysis.GetWatershedData();
      throw new JsonRpcDispatchException(
        "CIVIL3D.NOT_SUPPORTED",
        $"The Civil 3D .NET API cannot compute watersheds. Surface '{name}' currently has {existing.Count} watershed area(s) " +
        "computed in Civil 3D (Surface Properties > Analysis > Watersheds). Use drainage_workflow for a flow path instead.");
    });
  }

  public static Task<object?> SetSurfaceContourIntervalAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var minorInterval = PluginRuntime.GetRequiredDouble(parameters, "minorInterval");
    var majorInterval = PluginRuntime.GetRequiredDouble(parameters, "majorInterval");
    ValidateContourIntervals(minorInterval, majorInterval);

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, name, OpenMode.ForRead);

      var styleId = surface.StyleId;
      var style = CivilObjectUtils.GetRequiredObject<SurfaceStyle>(transaction, styleId, OpenMode.ForWrite);
      style.ContourStyle.MinorContourInterval = minorInterval;
      style.ContourStyle.MajorContourInterval = majorInterval;

      // The interval lives on the shared style, so every surface using it changes too.
      var affectedSurfaces = civilDoc.GetSurfaceIds()
        .Cast<ObjectId>()
        .Select(id => CivilObjectUtils.GetRequiredObject<CivilSurface>(transaction, id, OpenMode.ForRead))
        .Where(other => other.StyleId == styleId)
        .Select(other => other.Name)
        .ToList();

      return new Dictionary<string, object?>
      {
        ["surfaceName"] = surface.Name,
        ["style"] = CivilObjectUtils.GetName(style),
        ["affectedSurfaces"] = affectedSurfaces,
        ["minorInterval"] = minorInterval,
        ["majorInterval"] = majorInterval,
        ["applied"] = true,
        ["status"] = $"Contour intervals set: minor={minorInterval}, major={majorInterval}",
      };
    });
  }

  public static Task<object?> GetSurfaceStatisticsDetailedAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, name, OpenMode.ForRead);
      var generalProperties = surface.GetGeneralProperties();
      var terrainProperties = GetTerrainProperties(surface);
      var units = CivilObjectUtils.LinearUnits(database);

      return new Dictionary<string, object?>
      {
        ["surfaceName"] = surface.Name,
        ["minimumElevation"] = generalProperties.MinimumElevation,
        ["maximumElevation"] = generalProperties.MaximumElevation,
        ["meanElevation"] = generalProperties.MeanElevation,
        ["area2d"] = terrainProperties?.SurfaceArea2D,
        ["area3d"] = terrainProperties?.SurfaceArea3D,
        ["numberOfPoints"] = generalProperties.NumberOfPoints,
        ["numberOfTriangles"] = GetTriangleCount(surface),
        ["units"] = new Dictionary<string, object?>
        {
          ["horizontal"] = units,
          ["vertical"] = units,
          ["area"] = $"{units}^2",
        },
      };
    });
  }

  public static Task<object?> SampleSurfaceElevationsAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var method = PluginRuntime.GetRequiredString(parameters, "method");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, name, OpenMode.ForRead);
      var units = CivilObjectUtils.LinearUnits(database);
      var samples = new List<Dictionary<string, object?>>();

      if (method == "grid")
      {
        var gridSpacing = PluginRuntime.GetRequiredDouble(parameters, "gridSpacing");
        var extents = CivilObjectUtils.GetPropertyValue<Extents3d?>(surface, "GeometricExtents");
        if (extents == null)
        {
          throw new JsonRpcDispatchException("CIVIL3D.TRANSACTION_FAILED", $"Unable to get extents for surface '{name}'.");
        }

        var minX = extents.Value.MinPoint.X;
        var maxX = extents.Value.MaxPoint.X;
        var minY = extents.Value.MinPoint.Y;
        var maxY = extents.Value.MaxPoint.Y;

        if (gridSpacing <= 0)
        {
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "gridSpacing must be positive.");
        }

        var boundaryPoints = PluginRuntime.GetParameter(parameters, "boundary") is JsonArray
          ? ParseRequiredPoint2dArray(parameters, "boundary", "boundary needs at least 3 points.")
          : null;
        if (boundaryPoints is { Count: < 3 })
        {
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "boundary needs at least 3 points.");
        }

        if (boundaryPoints != null)
        {
          minX = Math.Max(minX, boundaryPoints.Cast<Point2d>().Min(p => p.X));
          maxX = Math.Min(maxX, boundaryPoints.Cast<Point2d>().Max(p => p.X));
          minY = Math.Max(minY, boundaryPoints.Cast<Point2d>().Min(p => p.Y));
          maxY = Math.Min(maxY, boundaryPoints.Cast<Point2d>().Max(p => p.Y));
        }

        var columns = Math.Floor((maxX - minX) / gridSpacing) + 1;
        var rows = Math.Floor((maxY - minY) / gridSpacing) + 1;
        if (columns * rows > MaxSampleCount)
        {
          throw new JsonRpcDispatchException(
            "CIVIL3D.INVALID_INPUT",
            $"gridSpacing={gridSpacing} would sample about {columns * rows:F0} points (limit {MaxSampleCount}). Increase gridSpacing or pass a smaller boundary.");
        }

        for (var x = minX; x <= maxX; x += gridSpacing)
        {
          for (var y = minY; y <= maxY; y += gridSpacing)
          {
            if (boundaryPoints != null && !IsPointInPolygon(x, y, boundaryPoints))
            {
              continue;
            }

            double elevation;
            try
            {
              elevation = InvokeSurfaceElevation(surface, x, y);
            }
            catch
            {
              continue;
            }

            samples.Add(new Dictionary<string, object?>
            {
              ["x"] = x,
              ["y"] = y,
              ["elevation"] = elevation,
            });
          }
        }
      }
      else if (method == "points")
      {
        var pointsNode = PluginRuntime.GetParameter(parameters, "points") as JsonArray
          ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "sampleSurfaceElevations with method=points requires 'points' array.");

        if (pointsNode.Count > MaxSampleCount)
        {
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"At most {MaxSampleCount} points per call.");
        }

        // Points outside the surface keep their slot with elevation=null so indexes still match the input.
        foreach (var pointNode in pointsNode.OfType<JsonObject>())
        {
          var x = pointNode["x"]!.GetValue<double>();
          var y = pointNode["y"]!.GetValue<double>();
          double? elevation;
          try
          {
            elevation = InvokeSurfaceElevation(surface, x, y);
          }
          catch
          {
            elevation = null;
          }

          samples.Add(new Dictionary<string, object?>
          {
            ["x"] = x,
            ["y"] = y,
            ["elevation"] = elevation,
          });
        }
      }
      else if (method == "transect")
      {
        var startNode = PluginRuntime.GetParameter(parameters, "startPoint") as JsonObject
          ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "sampleSurfaceElevations with method=transect requires 'startPoint'.");
        var endNode = PluginRuntime.GetParameter(parameters, "endPoint") as JsonObject
          ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "sampleSurfaceElevations with method=transect requires 'endPoint'.");
        var numSamples = (int?)((PluginRuntime.GetParameter(parameters, "numSamples") as JsonNode)?.GetValue<int>()) ?? 50;
        if (numSamples < 2) numSamples = 2;
        if (numSamples > MaxSampleCount)
        {
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"numSamples must be at most {MaxSampleCount}.");
        }

        var x0 = startNode["x"]!.GetValue<double>();
        var y0 = startNode["y"]!.GetValue<double>();
        var x1 = endNode["x"]!.GetValue<double>();
        var y1 = endNode["y"]!.GetValue<double>();
        var totalLength = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));

        for (var i = 0; i < numSamples; i++)
        {
          var t = (double)i / (numSamples - 1);
          var x = x0 + t * (x1 - x0);
          var y = y0 + t * (y1 - y0);
          double elevation;
          try
          {
            elevation = InvokeSurfaceElevation(surface, x, y);
          }
          catch
          {
            continue;
          }

          samples.Add(new Dictionary<string, object?>
          {
            ["x"] = x,
            ["y"] = y,
            ["station"] = t * totalLength,
            ["elevation"] = elevation,
          });
        }
      }
      else
      {
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Unknown sampling method '{method}'. Use 'grid', 'points', or 'transect'.");
      }

      return new Dictionary<string, object?>
      {
        ["surfaceName"] = name,
        ["method"] = method,
        ["sampleCount"] = samples.Count,
        ["samples"] = samples,
        ["units"] = new Dictionary<string, object?>
        {
          ["horizontal"] = units,
          ["vertical"] = units,
        },
      };
    });
  }

  public static Task<object?> CreateSurfaceFromDemAsync(JsonObject? parameters)
  {
    var filePath = FileBoundary.ResolveImportPath(
      PluginRuntime.GetRequiredString(parameters, "filePath"),
      ".dem", ".tif", ".tiff", ".asc", ".adf");
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var style = PluginRuntime.GetOptionalString(parameters, "style");
    var layer = PluginRuntime.GetOptionalString(parameters, "layer");
    var description = PluginRuntime.GetOptionalString(parameters, "description");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      EnsureSurfaceNameAvailable(civilDoc, transaction, name);
      var styleId = LookupUtils.GetSurfaceStyleId(civilDoc, transaction, style);

      var surfaceId = CreateTinSurface(name, styleId);
      var surface = CivilObjectUtils.GetRequiredObject<TinSurface>(transaction, surfaceId, OpenMode.ForWrite);
      try
      {
        surface.DEMFilesDefinition.AddDEMFile(filePath);
      }
      catch (Exception exception)
      {
        surface.Erase();
        throw new JsonRpcDispatchException("CIVIL3D.TRANSACTION_FAILED", $"Unable to import DEM file '{filePath}': {exception.Message}");
      }
      ApplySurfaceLayer(surface, layer, civilDoc, database, transaction);
      if (!string.IsNullOrWhiteSpace(description)) surface.Description = description;
      surface.Rebuild();

      return new Dictionary<string, object?>
      {
        ["name"] = surface.Name,
        ["handle"] = CivilObjectUtils.GetHandle(surface),
        ["filePath"] = filePath,
        ["created"] = true,
      };
    });
  }

  // ─── Private helpers for new methods ────────────────────────────────────

  private static Func<double, double, bool> BuildPolygonClip(Point2dCollection polygon)
  {
    var xs = new double[polygon.Count];
    var ys = new double[polygon.Count];
    for (var i = 0; i < polygon.Count; i++)
    {
      xs[i] = polygon[i].X;
      ys[i] = polygon[i].Y;
    }

    var minX = xs.Min();
    var maxX = xs.Max();
    var minY = ys.Min();
    var maxY = ys.Max();
    return (x, y) =>
    {
      if (x < minX || x > maxX || y < minY || y > maxY) return false;
      var inside = false;
      for (int i = 0, j = xs.Length - 1; i < xs.Length; j = i++)
      {
        if ((ys[i] > y) != (ys[j] > y) && x < (xs[j] - xs[i]) * (y - ys[i]) / (ys[j] - ys[i]) + xs[i])
        {
          inside = !inside;
        }
      }

      return inside;
    };
  }

  private static bool IsPointInPolygon(double x, double y, Point2dCollection polygon)
  {
    var count = polygon.Count;
    var inside = false;
    for (int i = 0, j = count - 1; i < count; j = i++)
    {
      var xi = polygon[i].X;
      var yi = polygon[i].Y;
      var xj = polygon[j].X;
      var yj = polygon[j].Y;
      if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi)
      {
        inside = !inside;
      }
    }

    return inside;
  }

  private static string MapSurfaceType(CivilSurface surface)
  {
    return surface switch
    {
      TinVolumeSurface => "TINVolume",
      GridVolumeSurface => "GridVolume",
      GridSurface => "Grid",
      _ => "TIN",
    };
  }

  private static double InvokeSurfaceElevation(CivilSurface surface, double x, double y)
  {
    try
    {
      return surface.FindElevationAtXY(x, y);
    }
    catch (Exception exception)
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.API_ERROR",
        $"Could not sample surface '{surface.Name}' at ({x}, {y}): {exception.Message}");
    }
  }

  private static TerrainSurfaceProperties? GetTerrainProperties(CivilSurface surface) => surface switch
  {
    TinSurface tinSurface => tinSurface.GetTerrainProperties(),
    GridSurface gridSurface => gridSurface.GetTerrainProperties(),
    _ => null,
  };

  private static int? GetTriangleCount(CivilSurface surface) => surface switch
  {
    TinSurface tinSurface => tinSurface.GetTinProperties().NumberOfTriangles,
    TinVolumeSurface volumeSurface => volumeSurface.GetTinProperties().NumberOfTriangles,
    _ => null,
  };

  private static ObjectId CreateTinSurface(string name, ObjectId styleId) => TinSurface.Create(name, styleId);

  // TinSurface.Create puts the surface on the current layer (usually "0"); Civil 3D's own UI uses the
  // drawing's object-layer setting for TIN surfaces instead.
  private static void ApplySurfaceLayer(
    CivilSurface surface,
    string? requestedLayer,
    Autodesk.Civil.ApplicationServices.CivilDocument civilDoc,
    Database database,
    Transaction transaction)
  {
    var layer = requestedLayer;
    if (string.IsNullOrWhiteSpace(layer))
    {
      try
      {
        layer = civilDoc.Settings.DrawingSettings.ObjectLayerSettings
          .GetObjectLayerSetting(Autodesk.Civil.Settings.SettingsObjectLayerType.TinSurface).LayerName;
      }
      catch
      {
        layer = null;
      }
    }

    if (!string.IsNullOrWhiteSpace(layer))
    {
      CivilObjectUtils.TrySetLayer(surface, layer, database, transaction);
    }
  }

  private static Point3dCollection ParseRequiredPoint3dArray(JsonObject? parameters, string name, string errorMessage)
  {
    var pointsNode = PluginRuntime.GetParameter(parameters, name) as JsonArray;
    if (pointsNode == null || pointsNode.Count == 0)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", errorMessage);
    }

    var points = new Point3dCollection();
    foreach (var pointNode in pointsNode)
    {
      if (pointNode is not JsonObject point)
      {
        continue;
      }

      var x = point["x"]?.GetValue<double>() ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Point is missing x.");
      var y = point["y"]?.GetValue<double>() ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Point is missing y.");
      var z = point["z"]?.GetValue<double>() ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Point is missing z.");
      points.Add(new Point3d(x, y, z));
    }

    if (points.Count == 0)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", errorMessage);
    }

    return points;
  }

  private static Point2dCollection ParseRequiredPoint2dArray(JsonObject? parameters, string name, string errorMessage)
  {
    var pointsNode = PluginRuntime.GetParameter(parameters, name) as JsonArray;
    if (pointsNode == null || pointsNode.Count == 0)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", errorMessage);
    }

    var points = new Point2dCollection();
    foreach (var pointNode in pointsNode)
    {
      if (pointNode is not JsonObject point)
      {
        continue;
      }

      var x = point["x"]?.GetValue<double>() ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Point is missing x.");
      var y = point["y"]?.GetValue<double>() ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Point is missing y.");
      points.Add(new Point2d(x, y));
    }

    if (points.Count == 0)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", errorMessage);
    }

    return points;
  }

  private static SurfaceBoundaryType ResolveBoundaryType(string boundaryType) => boundaryType.Trim().ToLowerInvariant() switch
  {
    "show" => SurfaceBoundaryType.Show,
    "hide" => SurfaceBoundaryType.Hide,
    "outer" => SurfaceBoundaryType.Outer,
    "dataclip" or "data_clip" or "data-clip" => SurfaceBoundaryType.DataClip,
    _ => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Unsupported surface boundary type '{boundaryType}'."),
  };

  private static void SetSurfaceDescription(CivilSurface surface, string? description)
  {
    if (!string.IsNullOrWhiteSpace(description))
    {
      surface.Description = description;
    }
  }

  private static void RebuildSurfaceIfAvailable(CivilSurface surface)
  {
    surface.Rebuild();
  }

  private static List<ObjectId> ExtractContourEntities(CivilSurface surface, double interval)
  {
    // ExtractContours(interval) starts at the surface minimum (96.41, 96.66…: seen live 11-25), so no
    // contour lands on a round/major elevation. Anchor the range to multiples of the interval instead.
    var properties = surface.GetGeneralProperties();
    var low = Math.Ceiling(properties.MinimumElevation / interval - 1e-9) * interval;
    var high = Math.Floor(properties.MaximumElevation / interval + 1e-9) * interval;
    if (high < low)
      return new List<ObjectId>();
    var contours = surface switch
    {
      TinSurface tinSurface => tinSurface.ExtractContours(low, high, interval),
      GridSurface gridSurface => gridSurface.ExtractContours(low, high, interval),
      _ => throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"Contour extraction is not supported for surface type '{surface.GetType().Name}'."),
    };
    return contours.Cast<ObjectId>().ToList();
  }

  // Callers run inside ReadAsync, whose transaction is never committed: the temporary volume
  // surface is discarded with it.
  private static VolumeSurfaceProperties GetVolumeProperties(
    Autodesk.Civil.ApplicationServices.CivilDocument civilDoc,
    Transaction transaction,
    CivilSurface baseSurface,
    CivilSurface comparisonSurface,
    double? cutFactor = null,
    double? fillFactor = null)
  {
    var volumeSurface = CreateTemporaryTinVolumeSurface(transaction, baseSurface, comparisonSurface);
    if (cutFactor.HasValue || fillFactor.HasValue)
    {
      volumeSurface.UpgradeOpen();
      if (cutFactor is double cutValue) volumeSurface.CutFactor = cutValue;
      if (fillFactor is double fillValue) volumeSurface.FillFactor = fillValue;
      volumeSurface.Rebuild();
    }

    return volumeSurface.GetVolumeProperties();
  }

  private static TinVolumeSurface CreateTemporaryTinVolumeSurface(Transaction transaction, CivilSurface baseSurface, CivilSurface comparisonSurface)
  {
    var name = $"mcp_tmp_volume_{Guid.NewGuid():N}";
    var surfaceId = TinVolumeSurface.Create(name, baseSurface.ObjectId, comparisonSurface.ObjectId);
    return CivilObjectUtils.GetRequiredObject<TinVolumeSurface>(transaction, surfaceId, OpenMode.ForRead);
  }

  private static double? ParseOptionalPositive(JsonObject? parameters, string name)
  {
    var value = PluginRuntime.GetOptionalDouble(parameters, name);
    if (value is <= 0)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"'{name}' must be greater than zero.");
    }

    return value;
  }

  private static void ValidateContourIntervals(double minorInterval, double majorInterval)
  {
    if (minorInterval <= 0 || majorInterval <= 0)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Contour intervals must be greater than zero.");
    }

    if (majorInterval < minorInterval || !IsMultipleOf(majorInterval, minorInterval))
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "majorInterval must be >= minorInterval and a whole multiple of it.");
    }
  }

  private static bool IsMultipleOf(double value, double step)
  {
    var ratio = value / step;
    return Math.Abs(ratio - Math.Round(ratio)) < 1e-6;
  }

  // Civil 3D cannot compare a volume surface against another surface and fails with an opaque API error.
  private static CivilSurface FindVolumeInputSurface(
    Autodesk.Civil.ApplicationServices.CivilDocument civilDoc,
    Transaction transaction,
    string surfaceName)
  {
    var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, surfaceName, OpenMode.ForRead);
    if (surface is TinVolumeSurface or GridVolumeSurface)
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"Surface '{surface.Name}' is a volume surface; use a TIN or grid surface as base and comparison.");
    }

    return surface;
  }

  // Opens only the matching surface for write (FindSurfaceByName(ForWrite) opens every surface it
  // walks past) and refuses data-shortcut references, which Civil 3D rejects with an opaque error.
  // Delete, style and analysis are local to the consuming drawing and valid on a data-shortcut reference;
  // edits of the surface definition (points, breaklines, boundaries, build options...) are not.
  private static CivilSurface FindSurfaceForWrite(
    Autodesk.Civil.ApplicationServices.CivilDocument civilDoc,
    Transaction transaction,
    string name,
    bool allowReference = false)
  {
    var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, name, OpenMode.ForRead);
    if (surface.IsReferenceObject && !allowReference)
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"Surface '{surface.Name}' is a data-shortcut reference; edit it in its source drawing.");
    }

    surface.UpgradeOpen();
    return surface;
  }

  private static void EnsureSurfaceNameAvailable(
    Autodesk.Civil.ApplicationServices.CivilDocument civilDoc,
    Transaction transaction,
    string name,
    ObjectId? except = null)
  {
    if (string.IsNullOrWhiteSpace(name))
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Surface name must not be empty.");
    }

    foreach (ObjectId objectId in civilDoc.GetSurfaceIds())
    {
      if (except is ObjectId skip && objectId == skip)
      {
        continue;
      }

      var existing = CivilObjectUtils.GetRequiredObject<CivilSurface>(transaction, objectId, OpenMode.ForRead);
      if (string.Equals(existing.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
      {
        throw new JsonRpcDispatchException("CIVIL3D.CONFLICT", $"A surface named '{existing.Name}' already exists. Choose another name or delete it first.");
      }
    }
  }

  private static List<string>? ParseOptionalHandles(JsonObject? parameters, string name)
  {
    if (PluginRuntime.GetParameter(parameters, name) is not JsonArray array)
    {
      return null;
    }

    var handles = array
      .Select(node => node?.GetValue<string>()?.Trim())
      .Where(handle => !string.IsNullOrEmpty(handle))
      .Select(handle => handle!)
      .ToList();
    return handles.Count == 0 ? null : handles;
  }

  private static ObjectIdCollection ResolveEntityIds(Database database, Transaction transaction, IEnumerable<string> handles)
  {
    var ids = new ObjectIdCollection();
    foreach (var handle in handles)
    {
      if (!long.TryParse(handle, System.Globalization.NumberStyles.HexNumber, null, out var value) ||
          !database.TryGetObjectId(new Handle(value), out var id) ||
          id.IsErased ||
          transaction.GetObject(id, OpenMode.ForRead) is not Autodesk.AutoCAD.DatabaseServices.Entity)
      {
        throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"No drawing entity with handle '{handle}'.");
      }

      ids.Add(id);
    }

    return ids;
  }
}
