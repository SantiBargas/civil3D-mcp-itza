using System.Text.Json.Nodes;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil.DatabaseServices;
using AcDbObject = Autodesk.AutoCAD.DatabaseServices.DBObject;

namespace Civil3DMcpPlugin;

/// <summary>
/// Backend commands for Civil 3D catchment management.
/// Uses the verified Autodesk.Civil.DatabaseServices.Catchment class from AeccDbMgd.dll.
/// CatchmentGroup collection access uses reflection for forward-compatibility with 2023+ API.
/// </summary>
public static class CatchmentCommands
{
  // ──────────────────────────────────────────────
  //  List Catchment Groups
  // ──────────────────────────────────────────────
  public static Task<object?> ListCatchmentGroupsAsync()
  {
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var groupIds = GetCatchmentGroupIds(civilDoc, database);
      var groups = new List<Dictionary<string, object?>>();

      foreach (var groupId in groupIds)
      {
        var groupObj = transaction.GetObject(groupId, OpenMode.ForRead);
        if (groupObj == null) continue;

        var name = CivilObjectUtils.GetName(groupObj) ?? "(unnamed)";
        var handle = CivilObjectUtils.GetHandle(groupObj);

        // Enumerate catchments in this group
        var catchmentIds = GetCatchmentIdsInGroup(groupObj);
        var catchmentNames = new List<string>();
        foreach (var cId in catchmentIds)
        {
          var cObj = transaction.GetObject(cId, OpenMode.ForRead);
          var cName = CivilObjectUtils.GetName(cObj);
          if (cName != null) catchmentNames.Add(cName);
        }

        groups.Add(new Dictionary<string, object?>
        {
          ["name"] = name,
          ["handle"] = handle,
          ["catchmentCount"] = catchmentNames.Count,
          ["catchmentNames"] = catchmentNames,
        });
      }

      return new Dictionary<string, object?>
      {
        ["groups"] = groups,
        ["totalGroups"] = groups.Count,
      };
    });
  }

  // ──────────────────────────────────────────────
  //  Get Catchment Group (detailed)
  // ──────────────────────────────────────────────
  public static Task<object?> GetCatchmentGroupAsync(JsonObject? parameters)
  {
    var groupName = PluginRuntime.GetRequiredString(parameters, "groupName");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var groupId = FindCatchmentGroupByName(civilDoc, database, transaction, groupName);
      var groupObj = transaction.GetObject(groupId, OpenMode.ForRead);
      var catchmentIds = GetCatchmentIdsInGroup(groupObj);

      var catchments = new List<Dictionary<string, object?>>();
      foreach (var cId in catchmentIds)
      {
        var catchment = CivilObjectUtils.GetRequiredObject<Catchment>(transaction, cId, OpenMode.ForRead);
        catchments.Add(ToCatchmentSummary(catchment));
      }

      return new Dictionary<string, object?>
      {
        ["groupName"] = CivilObjectUtils.GetName(groupObj),
        ["handle"] = CivilObjectUtils.GetHandle(groupObj!),
        ["catchments"] = catchments,
        ["catchmentCount"] = catchments.Count,
      };
    });
  }

  // ──────────────────────────────────────────────
  //  List All Catchments (across all groups)
  // ──────────────────────────────────────────────
  public static Task<object?> ListCatchmentsAsync()
  {
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var groupIds = GetCatchmentGroupIds(civilDoc, database);
      var allCatchments = new List<Dictionary<string, object?>>();

      foreach (var groupId in groupIds)
      {
        var groupObj = transaction.GetObject(groupId, OpenMode.ForRead);
        var groupName = CivilObjectUtils.GetName(groupObj) ?? "(unnamed)";
        var catchmentIds = GetCatchmentIdsInGroup(groupObj);

        foreach (var cId in catchmentIds)
        {
          var catchment = CivilObjectUtils.GetRequiredObject<Catchment>(transaction, cId, OpenMode.ForRead);
          var summary = ToCatchmentSummary(catchment);
          summary["groupName"] = groupName;
          allCatchments.Add(summary);
        }
      }

      return new Dictionary<string, object?>
      {
        ["catchments"] = allCatchments,
        ["totalCatchments"] = allCatchments.Count,
      };
    });
  }

  // ──────────────────────────────────────────────
  //  Get Catchment Properties (detailed)
  // ──────────────────────────────────────────────
  public static Task<object?> GetCatchmentPropertiesAsync(JsonObject? parameters)
  {
    var catchmentName = PluginRuntime.GetRequiredString(parameters, "catchmentName");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var catchment = FindCatchmentByName(civilDoc, database, transaction, catchmentName, OpenMode.ForRead);
      return ToCatchmentDetail(catchment, transaction);
    });
  }

  // ──────────────────────────────────────────────
  //  Set Catchment Properties (edit)
  // ──────────────────────────────────────────────
  public static Task<object?> SetCatchmentPropertiesAsync(JsonObject? parameters)
  {
    var catchmentName = PluginRuntime.GetRequiredString(parameters, "catchmentName");

    // Optional editable properties
    var runoffCoefficient = PluginRuntime.GetOptionalDouble(parameters, "runoffCoefficient");
    var manningsCoefficient = PluginRuntime.GetOptionalDouble(parameters, "manningsCoefficient");
    var curveNumber = PluginRuntime.GetOptionalDouble(parameters, "curveNumber");
    var description = PluginRuntime.GetOptionalString(parameters, "description");
    var newName = PluginRuntime.GetOptionalString(parameters, "newName");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var catchment = FindCatchmentByName(civilDoc, database, transaction, catchmentName, OpenMode.ForWrite);
      var changes = new List<string>();

      if (runoffCoefficient.HasValue)
      {
        catchment.RunoffCoefficient = runoffCoefficient.Value;
        changes.Add($"RunoffCoefficient={runoffCoefficient.Value}");
      }

      if (manningsCoefficient.HasValue)
      {
        TrySetDeprecatedProperty(catchment, manningsCoefficient.Value, "ManningsCoefficient");
        changes.Add($"ManningsCoefficient={manningsCoefficient.Value}");
      }

      if (curveNumber.HasValue)
      {
        TrySetDeprecatedProperty(catchment, (int)Math.Round(curveNumber.Value), "CompositeCurveNumber", "CurveNumber");
        changes.Add($"CurveNumber={curveNumber.Value}");
      }

      if (!string.IsNullOrWhiteSpace(description))
      {
        catchment.Description = description;
        changes.Add($"Description={description}");
      }

      if (!string.IsNullOrWhiteSpace(newName))
      {
        catchment.Name = newName;
        changes.Add($"Name={newName}");
      }

      if (changes.Count == 0)
      {
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT",
          "setCatchmentProperties requires at least one property to change (runoffCoefficient, manningsCoefficient, curveNumber, description, newName).");
      }

      return new Dictionary<string, object?>
      {
        ["catchmentName"] = catchment.Name,
        ["handle"] = CivilObjectUtils.GetHandle(catchment),
        ["changes"] = changes,
        ["updatedProperties"] = ToCatchmentSummary(catchment),
      };
    });
  }

  // ──────────────────────────────────────────────
  //  Copy Catchment To Group
  // ──────────────────────────────────────────────
  public static Task<object?> CopyCatchmentToGroupAsync(JsonObject? parameters)
  {
    var catchmentName = PluginRuntime.GetRequiredString(parameters, "catchmentName");
    var targetGroupName = PluginRuntime.GetRequiredString(parameters, "targetGroupName");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var catchment = FindCatchmentByName(civilDoc, database, transaction, catchmentName, OpenMode.ForRead);
      var targetGroupId = FindCatchmentGroupByName(civilDoc, database, transaction, targetGroupName);

      // Catchment.CreateCopy is a static method: Catchment.CreateCopy(ObjectId catchmentId, ObjectId groupId)
      var newCatchmentId = Catchment.CreateCopy(catchment.ObjectId, targetGroupId);
      var newCatchment = CivilObjectUtils.GetRequiredObject<Catchment>(transaction, newCatchmentId, OpenMode.ForRead);

      return new Dictionary<string, object?>
      {
        ["sourceCatchment"] = catchmentName,
        ["targetGroup"] = targetGroupName,
        ["newCatchmentName"] = newCatchment.Name,
        ["newCatchmentHandle"] = CivilObjectUtils.GetHandle(newCatchment),
      };
    });
  }

  // ──────────────────────────────────────────────
  //  Get Catchment Flow Path
  // ──────────────────────────────────────────────
  public static Task<object?> GetCatchmentFlowPathAsync(JsonObject? parameters)
  {
    var catchmentName = PluginRuntime.GetRequiredString(parameters, "catchmentName");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var catchment = FindCatchmentByName(civilDoc, database, transaction, catchmentName, OpenMode.ForRead);

      var flowPath = CivilObjectUtils.GetPropertyValue<object>(catchment, "FlowPath")
        ?? CivilObjectUtils.InvokeMethod(catchment, "GetFlowPath");
      if (flowPath == null)
      {
        return new Dictionary<string, object?>
        {
          ["catchmentName"] = catchmentName,
          ["hasFlowPath"] = false,
          ["points"] = new List<object>(),
        };
      }

      // Extract flow path points via reflection since FlowPath might be an entity with geometry
      var points = new List<Dictionary<string, double>>();
      try
      {
        // Try to get points from the flow path object
        var pointsCollection = Civil3DCompatibility.GetPropertyValue(flowPath, "Points");
        if (pointsCollection != null)
        {
          if (pointsCollection is Point3dCollection pt3dCol)
          {
            foreach (Point3d pt in pt3dCol)
            {
              points.Add(new Dictionary<string, double>
              {
                ["x"] = pt.X,
                ["y"] = pt.Y,
                ["z"] = pt.Z,
              });
            }
          }
        }
      }
      catch
      {
        // Flow path geometry extraction failed — return empty
      }

      return new Dictionary<string, object?>
      {
        ["catchmentName"] = catchmentName,
        ["hasFlowPath"] = true,
        ["pointCount"] = points.Count,
        ["points"] = points,
      };
    });
  }

  // ──────────────────────────────────────────────
  //  Get Catchment Boundary
  // ──────────────────────────────────────────────
  public static Task<object?> GetCatchmentBoundaryAsync(JsonObject? parameters)
  {
    var catchmentName = PluginRuntime.GetRequiredString(parameters, "catchmentName");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var catchment = FindCatchmentByName(civilDoc, database, transaction, catchmentName, OpenMode.ForRead);

      var points2d = new List<Dictionary<string, double>>();
      try
      {
        var boundary2d = catchment.BoundaryPolyline2d;
        if (boundary2d != null)
        {
          foreach (Point2d pt in boundary2d)
          {
            points2d.Add(new Dictionary<string, double>
            {
              ["x"] = pt.X,
              ["y"] = pt.Y,
            });
          }
        }
      }
      catch
      {
        // Boundary extraction failed
      }

      var points3d = new List<Dictionary<string, double>>();
      try
      {
        var boundary3d = catchment.BoundaryPolyline3d;
        if (boundary3d != null)
        {
          foreach (Point3d pt in boundary3d)
          {
            points3d.Add(new Dictionary<string, double>
            {
              ["x"] = pt.X,
              ["y"] = pt.Y,
              ["z"] = pt.Z,
            });
          }
        }
      }
      catch
      {
        // 3D boundary extraction failed
      }

      return new Dictionary<string, object?>
      {
        ["catchmentName"] = catchmentName,
        ["boundary2dPointCount"] = points2d.Count,
        ["boundary2dPoints"] = points2d,
        ["boundary3dPointCount"] = points3d.Count,
        ["boundary3dPoints"] = points3d,
      };
    });
  }

  // ──────────────────────────────────────────────
  //  Create Catchment
  // ──────────────────────────────────────────────
  public static Task<object?> CreateCatchmentAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "catchmentName");
    var groupName = PluginRuntime.GetRequiredString(parameters, "groupName");
    var surfaceName = PluginRuntime.GetRequiredString(parameters, "surfaceName");
    var boundary = ReadBoundary(parameters);
    var styleName = PluginRuntime.GetOptionalString(parameters, "styleName");
    var networkName = PluginRuntime.GetOptionalString(parameters, "networkName");
    var structureName = PluginRuntime.GetOptionalString(parameters, "structureName");
    var runoffCoefficient = PluginRuntime.GetOptionalDouble(parameters, "runoffCoefficient");
    var timeOfConcentration = PluginRuntime.GetOptionalDouble(parameters, "timeOfConcentration");
    if ((networkName == null) != (structureName == null))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Give networkName and structureName together (the structure the catchment discharges into).");

    return CivilExecution.WriteAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (Autodesk.Civil.ApplicationServices.CivilDocument)civilDocObject;
      if (TryFindCatchment(civilDoc, database, transaction, name) != null)
        throw new JsonRpcDispatchException("CIVIL3D.CONFLICT", $"A catchment named '{name}' already exists. Nothing was created.");

      var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, surfaceName, OpenMode.ForRead);
      Structure? structure = null;
      Network? network = null;
      if (networkName != null)
      {
        network = PipeNetworkCommands.FindPipeNetworkByName(civilDoc, transaction, networkName, OpenMode.ForRead);
        structure = PipeNetworkCommands.FindStructureByName(network, transaction, structureName!, OpenMode.ForRead);
      }

      var groupCreated = false;
      ObjectId groupId;
      try
      {
        groupId = FindCatchmentGroupByName(civilDoc, database, transaction, groupName);
      }
      catch (JsonRpcDispatchException)
      {
        groupId = CatchmentGroup.Create(database, groupName);
        groupCreated = true;
      }

      var styleId = ResolveCatchmentStyle(civilDoc, transaction, styleName);
      var points = new Point3dCollection();
      foreach (var point in boundary) points.Add(point);
      ObjectId catchmentId;
      try
      {
        catchmentId = Catchment.Create(name, styleId, groupId, surface.ObjectId, points);
      }
      catch (Exception exception)
      {
        throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"Creating catchment '{name}' failed: {exception.Message.TrimEnd('.')}. Nothing was created.");
      }

      var catchment = CivilObjectUtils.GetRequiredObject<Catchment>(transaction, catchmentId, OpenMode.ForWrite);
      if (runoffCoefficient.HasValue) catchment.RunoffCoefficient = runoffCoefficient.Value;
      if (timeOfConcentration.HasValue) catchment.TimeOfConcentration = timeOfConcentration.Value;
      if (structure != null)
      {
        try
        {
          catchment.ReferenceDischargeObjectId = structure.ObjectId;
        }
        catch (Exception exception)
        {
          throw new JsonRpcDispatchException(
            "CIVIL3D.API_ERROR",
            $"Catchment '{name}' could not discharge into structure '{structure.Name}': {exception.Message} Nothing was created.");
        }
      }

      var detail = ToCatchmentDetail(catchment, transaction);
      detail["groupCreated"] = groupCreated;
      detail["created"] = true;
      return detail;
    });
  }

  // ──────────────────────────────────────────────
  //  Accumulate flows through a gravity network
  // ──────────────────────────────────────────────
  // Rational method with one design intensity: each structure receives C·A of the catchments that discharge into
  // it, and every pipe carries the C·A of everything upstream. Flow direction: from the higher to the lower pipe end.
  public static Task<object?> AccumulateFlowsAsync(JsonObject? parameters)
  {
    var networkName = PluginRuntime.GetRequiredString(parameters, "networkName");
    var intensity = PluginRuntime.GetOptionalDouble(parameters, "rainfallIntensity")
      ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "rainfallIntensity is required (mm/h in metric drawings, in/h in imperial).");
    var defaultC = PluginRuntime.GetOptionalDouble(parameters, "runoffCoefficient");

    return CivilExecution.ReadAsync<object?>((doc, civilDocObject, database, transaction) =>
    {
      var civilDoc = (Autodesk.Civil.ApplicationServices.CivilDocument)civilDocObject;
      var units = CivilObjectUtils.LinearUnits(database);
      if (units == "other")
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "accumulate_flows needs a drawing in meters or feet (INSUNITS).");
      var metric = units == "meters";
      var network = PipeNetworkCommands.FindPipeNetworkByName(civilDoc, transaction, networkName, OpenMode.ForRead);

      var structures = new Dictionary<ObjectId, Structure>();
      foreach (ObjectId id in network.GetStructureIds())
        structures[id] = CivilObjectUtils.GetRequiredObject<Structure>(transaction, id, OpenMode.ForRead);

      var localCA = structures.Keys.ToDictionary(id => id, _ => 0.0);
      var localArea = structures.Keys.ToDictionary(id => id, _ => 0.0);
      var catchmentRows = new List<Dictionary<string, object?>>();
      var warnings = new List<string>();
      foreach (var groupId in GetCatchmentGroupIds(civilDoc, database))
      {
        foreach (var catchmentId in GetCatchmentIdsInGroup(transaction.GetObject(groupId, OpenMode.ForRead)))
        {
          var catchment = CivilObjectUtils.GetRequiredObject<Catchment>(transaction, catchmentId, OpenMode.ForRead);
          var target = DischargeStructureId(catchment);
          if (target.IsNull || !structures.ContainsKey(target)) continue;
          var c = SafeGet(() => catchment.RunoffCoefficient);
          if (c is not > 0)
          {
            if (defaultC is null) { warnings.Add($"Catchment '{catchment.Name}' has no runoff coefficient and no default was given: skipped."); continue; }
            c = defaultC;
          }
          var area = catchment.Area2d;
          localCA[target] += c!.Value * area;
          localArea[target] += area;
          catchmentRows.Add(new Dictionary<string, object?>
          {
            ["catchment"] = catchment.Name,
            ["structure"] = structures[target].Name,
            ["area"] = Math.Round(AreaInFlowUnits(area, metric), 4),
            ["runoffCoefficient"] = c,
          });
        }
      }

      var pipes = new List<(Pipe Pipe, ObjectId Up, ObjectId Down)>();
      foreach (ObjectId id in network.GetPipeIds())
      {
        var pipe = CivilObjectUtils.GetRequiredObject<Pipe>(transaction, id, OpenMode.ForRead);
        var startUp = pipe.StartPoint.Z >= pipe.EndPoint.Z;
        var up = startUp ? pipe.StartStructureId : pipe.EndStructureId;
        var down = startUp ? pipe.EndStructureId : pipe.StartStructureId;
        if (up.IsNull) { warnings.Add($"Pipe '{pipe.Name}' has no upstream structure: it only carries what reaches it, nothing."); }
        pipes.Add((pipe, up, down));
      }

      // Kahn's topological order over structures; a cycle means the network has a loop or a reversed pipe.
      var incoming = structures.Keys.ToDictionary(id => id, _ => 0);
      foreach (var (_, up, down) in pipes)
        if (!up.IsNull && !down.IsNull && incoming.ContainsKey(down)) incoming[down]++;
      var queue = new Queue<ObjectId>(incoming.Where(entry => entry.Value == 0).Select(entry => entry.Key));
      var totalCA = new Dictionary<ObjectId, double>(localCA);
      var totalArea = new Dictionary<ObjectId, double>(localArea);
      var pipeCA = new Dictionary<ObjectId, (double CA, double Area)>();
      var visited = 0;
      while (queue.Count > 0)
      {
        var id = queue.Dequeue();
        visited++;
        foreach (var (pipe, up, down) in pipes.Where(entry => entry.Up == id))
        {
          pipeCA[pipe.ObjectId] = (totalCA[id], totalArea[id]);
          if (down.IsNull || !totalCA.ContainsKey(down)) continue;
          totalCA[down] += totalCA[id];
          totalArea[down] += totalArea[id];
          if (--incoming[down] == 0) queue.Enqueue(down);
        }
      }
      if (visited < structures.Count)
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"Network '{networkName}' has a loop (or pipes whose slope points upstream): flows cannot be accumulated. Structures left: {string.Join(", ", incoming.Where(entry => entry.Value > 0).Select(entry => structures[entry.Key].Name))}.");

      double Flow(double ca) => metric ? ca * intensity / 3.6e6 : ca / 43560.0 * intensity;
      var flowUnits = metric ? "m3/s" : "cfs";
      var pipeRows = pipes.Select(entry =>
      {
        var (ca, area) = pipeCA.TryGetValue(entry.Pipe.ObjectId, out var value) ? value : (0.0, 0.0);
        return new Dictionary<string, object?>
        {
          ["pipe"] = entry.Pipe.Name,
          ["from"] = entry.Up.IsNull ? null : structures[entry.Up].Name,
          ["to"] = entry.Down.IsNull || !structures.ContainsKey(entry.Down) ? null : structures[entry.Down].Name,
          ["contributingArea"] = Math.Round(AreaInFlowUnits(area, metric), 4),
          ["weightedC"] = area > 0 ? Math.Round(ca / area, 3) : null,
          ["designFlow"] = Math.Round(Flow(ca), 5),
        };
      }).ToList();

      return new Dictionary<string, object?>
      {
        ["networkName"] = network.Name,
        ["method"] = "rational",
        ["rainfallIntensity"] = intensity,
        ["intensityUnits"] = metric ? "mm/h" : "in/h",
        ["areaUnits"] = metric ? "ha" : "ac",
        ["flowUnits"] = flowUnits,
        ["catchments"] = catchmentRows,
        ["pipes"] = pipeRows,
        ["perPipeDesignFlows"] = pipeRows.Select(row => new Dictionary<string, object?> { ["pipeName"] = row["pipe"], ["designFlow"] = row["designFlow"] }).ToList(),
        ["warnings"] = warnings,
        ["note"] = "One design intensity for the whole network (no time-of-concentration routing). perPipeDesignFlows can be passed to civil3d_pipe size_network.",
      };
    });
  }

  private static double AreaInFlowUnits(double drawingArea, bool metric) => metric ? drawingArea / 10000.0 : drawingArea / 43560.0;

  private static ObjectId DischargeStructureId(Catchment catchment)
  {
    try { return catchment.ReferenceDischargeObjectId; }
    catch { return ObjectId.Null; }
  }

  private static Catchment? TryFindCatchment(object civilDoc, Database database, Transaction transaction, string name)
  {
    try { return FindCatchmentByName(civilDoc, database, transaction, name, OpenMode.ForRead); }
    catch (JsonRpcDispatchException) { return null; }
  }

  private static ObjectId ResolveCatchmentStyle(Autodesk.Civil.ApplicationServices.CivilDocument civilDoc, Transaction transaction, string? styleName)
  {
    var names = new List<string>();
    foreach (ObjectId id in civilDoc.Styles.CatchmentStyles)
    {
      var style = CivilObjectUtils.GetRequiredObject<Autodesk.Civil.DatabaseServices.Styles.StyleBase>(transaction, id, OpenMode.ForRead);
      if (styleName == null || string.Equals(style.Name, styleName, StringComparison.OrdinalIgnoreCase)) return id;
      names.Add(style.Name);
    }
    throw ResponseShapes.NotFound("Catchment style", styleName ?? "(any)", names);
  }

  private static List<Point3d> ReadBoundary(JsonObject? parameters)
  {
    var array = PluginRuntime.GetParameter(parameters, "boundary") as JsonArray
      ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "boundary is required: an array of {x, y} vertices (at least 3).");
    var points = new List<Point3d>();
    foreach (var node in array)
    {
      if (node is not JsonObject vertex || vertex["x"] is null || vertex["y"] is null)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Each boundary vertex needs numeric x and y.");
      points.Add(new Point3d(vertex["x"]!.GetValue<double>(), vertex["y"]!.GetValue<double>(), vertex["z"]?.GetValue<double>() ?? 0.0));
    }
    if (points.Count > 1 && points[0].DistanceTo(points[^1]) < 1e-9) points.RemoveAt(points.Count - 1);
    if (points.Count < 3)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "boundary needs at least 3 distinct vertices.");
    // Catchment.Create rejects an open ring ("Boundary is not a closed polygon"): repeat the first vertex.
    points.Add(points[0]);
    return points;
  }

  // ──────────────────────────────────────────────
  //  Helpers
  // ──────────────────────────────────────────────

  /// <summary>
  /// Gets catchment group ObjectIds from CivilDocument.GetCatchmentGroups() via reflection
  /// for forward-compatibility. Falls back to Database extension method.
  /// </summary>
  private static List<ObjectId> GetCatchmentGroupIds(object civilDoc, Database database)
  {
    var ids = new List<ObjectId>();
    if (Civil3DCompatibility.TryInvokeMethod(civilDoc, "GetCatchmentGroups", out var result))
    {
      foreach (var id in CivilObjectUtils.ToObjectIds(result))
      {
        ids.Add(id);
      }
    }

    if (ids.Count > 0) return ids;

    if (Civil3DCompatibility.TryInvokeLoadedStaticMethod(
      "GetCivilCatchmentGroups", typeof(Database), out result, database))
    {
      foreach (var id in CivilObjectUtils.ToObjectIds(result))
      {
        ids.Add(id);
      }
    }

    return ids;
  }

  /// <summary>
  /// Gets catchment ObjectIds from a group object. Group typically has a method or
  /// property to enumerate its child catchment IDs.
  /// </summary>
  private static List<ObjectId> GetCatchmentIdsInGroup(AcDbObject? groupObj)
  {
    if (groupObj == null) return new List<ObjectId>();

    // The real API is GetAllCatchmentIds (2026 and 2027); "GetCatchmentIds" never existed, so every group listed empty.
    if (groupObj is CatchmentGroup group)
      return group.GetAllCatchmentIds().Cast<ObjectId>().Where(id => !id.IsErased).ToList();

    var ids = new List<ObjectId>();

    if (Civil3DCompatibility.TryInvokeMethod(groupObj, "GetCatchmentIds", out var result))
    {
      foreach (var id in CivilObjectUtils.ToObjectIds(result))
      {
        ids.Add(id);
      }
    }

    if (ids.Count > 0) return ids;

    result = Civil3DCompatibility.GetPropertyValue(groupObj, "CatchmentIds");
    if (result != null)
    {
      foreach (var id in CivilObjectUtils.ToObjectIds(result))
      {
        ids.Add(id);
      }
    }

    return ids;
  }

  private static ObjectId FindCatchmentGroupByName(object civilDoc, Database database, Transaction transaction, string name)
  {
    var groupIds = GetCatchmentGroupIds(civilDoc, database);
    foreach (var gId in groupIds)
    {
      var groupObj = transaction.GetObject(gId, OpenMode.ForRead);
      var gName = CivilObjectUtils.GetName(groupObj);
      if (string.Equals(gName, name, StringComparison.OrdinalIgnoreCase))
      {
        return gId;
      }
    }

    throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Catchment group '{name}' was not found.");
  }

  private static Catchment FindCatchmentByName(object civilDoc, Database database, Transaction transaction, string name, OpenMode openMode)
  {
    var groupIds = GetCatchmentGroupIds(civilDoc, database);
    foreach (var gId in groupIds)
    {
      var groupObj = transaction.GetObject(gId, OpenMode.ForRead);
      var catchmentIds = GetCatchmentIdsInGroup(groupObj);

      foreach (var cId in catchmentIds)
      {
        var catchment = CivilObjectUtils.GetRequiredObject<Catchment>(transaction, cId, openMode);
        if (string.Equals(catchment.Name, name, StringComparison.OrdinalIgnoreCase))
        {
          return catchment;
        }
      }
    }

    throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Catchment '{name}' was not found in any group.");
  }

  private static Dictionary<string, object?> ToCatchmentSummary(Catchment catchment)
  {
    return new Dictionary<string, object?>
    {
      ["name"] = catchment.Name,
      ["handle"] = CivilObjectUtils.GetHandle(catchment),
      ["area2d"] = SafeGet(() => catchment.Area2d),
      ["perimeter2d"] = SafeGet(() => catchment.Perimeter2d),
      ["runoffCoefficient"] = SafeGet(() => catchment.RunoffCoefficient),
      ["curveNumber"] = SafeGetDouble(catchment, "CompositeCurveNumber", "CurveNumber"),
      ["timeOfConcentration"] = SafeGet(() => catchment.TimeOfConcentration),
      ["referenceSurfaceName"] = SafeGetStr(() => catchment.ReferenceSurfaceName),
    };
  }

  private static Dictionary<string, object?> ToCatchmentDetail(Catchment catchment, Transaction transaction)
  {
    var detail = ToCatchmentSummary(catchment);

    // Additional detailed properties
    detail["description"] = SafeGetStr(() => catchment.Description);
    detail["manningsCoefficient"] = SafeGetDouble(catchment, "ManningsCoefficient");
    detail["imperviousArea"] = SafeGet(() => catchment.ImperviousArea);
    detail["unconnectedImperviousArea"] = SafeGetDouble(catchment, "UnconnectedImperviousArea");
    detail["hydrologicalSoilGroup"] = SafeGetEnumText(catchment, "HydrologicalSoilGroup");
    detail["hydrologicallyMostDistantLength"] = SafeGetDouble(catchment, "FlowPathLength", "HydrologicallyMostDistantLength");
    detail["antecedentWetness"] = SafeGetEnumText(catchment, "AntecedentWetness");
    detail["exclusionary"] = SafeGet(() => catchment.Exclusionary);
    detail["referencePipeNetworkName"] = SafeGetStr(() => catchment.ReferencePipeNetworkName);
    detail["referencePipeNetworkStructureName"] = SafeGetStringProperty(catchment, "ReferenceDischargeObjectName", "ReferencePipeNetworkStructureName");
    detail["timeOfConcentrationCalculationMethod"] = SafeGetEnumText(catchment, "TimeOfConcentrationCalculationMethod");

    // Discharge point
    try
    {
      var dp = catchment.DischargePoint;
      detail["dischargePoint"] = new Dictionary<string, double>
      {
        ["x"] = dp.X,
        ["y"] = dp.Y,
        ["z"] = dp.Z,
      };
    }
    catch
    {
      detail["dischargePoint"] = null;
    }

    // Hydrologically most distant point
    try
    {
      var hmdp = catchment.HydrologicallyMostDistantPoint;
      detail["hydrologicallyMostDistantPoint"] = new Dictionary<string, double>
      {
        ["x"] = hmdp.X,
        ["y"] = hmdp.Y,
        ["z"] = hmdp.Z,
      };
    }
    catch
    {
      detail["hydrologicallyMostDistantPoint"] = null;
    }

    // Containing group name
    try
    {
      var groupId = catchment.ContainingGroupId;
      if (!groupId.IsNull)
      {
        var groupObj = transaction.GetObject(groupId, OpenMode.ForRead);
        detail["containingGroupName"] = CivilObjectUtils.GetName(groupObj);
      }
    }
    catch
    {
      detail["containingGroupName"] = null;
    }

    return detail;
  }

  private static double? SafeGet(Func<double> getter)
  {
    try { return getter(); }
    catch { return null; }
  }

  private static bool? SafeGet(Func<bool> getter)
  {
    try { return getter(); }
    catch { return null; }
  }

  private static string? SafeGetStr(Func<string?> getter)
  {
    try { return getter(); }
    catch { return null; }
  }

  private static double? SafeGetDouble(object target, params string[] propertyNames)
  {
    foreach (var propertyName in propertyNames)
    {
      var value = CivilObjectUtils.GetDoubleProperty(target, propertyName);
      if (value.HasValue)
        return value.Value;
    }

    return null;
  }

  private static string? SafeGetStringProperty(object target, params string[] propertyNames)
  {
    foreach (var propertyName in propertyNames)
    {
      var value = CivilObjectUtils.GetStringProperty(target, propertyName);
      if (!string.IsNullOrWhiteSpace(value))
        return value;
    }

    return null;
  }

  private static string? SafeGetEnumText(object target, params string[] propertyNames)
  {
    foreach (var propertyName in propertyNames)
    {
      var value = Civil3DCompatibility.GetPropertyValue(target, propertyName);
      if (value != null) return value.ToString();
    }

    return null;
  }

  private static void TrySetDeprecatedProperty(object target, object value, params string[] propertyNames)
  {
    foreach (var propertyName in propertyNames)
    {
      if (Civil3DCompatibility.TrySetProperty(target, propertyName, value)) return;
    }
  }
}
