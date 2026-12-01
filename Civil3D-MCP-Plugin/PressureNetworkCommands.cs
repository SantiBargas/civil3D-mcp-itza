using System.Collections;
using System.Text.Json.Nodes;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using Autodesk.Civil.DatabaseServices.Styles;
using AcDbObject = Autodesk.AutoCAD.DatabaseServices.DBObject;

namespace Civil3DMcpPlugin;

/// <summary>
/// Handlers for pressure network MCP tools.
///
/// Civil 3D API notes (reflection-based late binding):
///   AeccPressureNetwork   -- top-level network object
///   AeccPressurePipe      -- pipe segment (InnerDiameter, Length3D, Material, CoverDepth)
///   AeccPressureFitting   -- fitting (elbow, tee, reducer, cap)
///   AeccPressureAppurtenance -- valve, hydrant, meter, ARV, etc.
///
/// The API surface lives in AeccDbMgd.dll. We access it via reflection so the
/// plugin builds without a direct assembly reference and tolerates minor
/// version differences between Civil 3D releases.
/// </summary>
public static class PressureNetworkCommands
{
  // -------------------------------------------------------------------------
  // listPressureNetworks
  // -------------------------------------------------------------------------

  public static Task<object?> ListPressureNetworksAsync()
  {
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var networks = EnumeratePressureNetworks(civilDoc, transaction, OpenMode.ForRead)
        .Select(net => ToPressureNetworkSummary(net, transaction))
        .ToList();

      return new Dictionary<string, object?> { ["networks"] = networks };
    });
  }

  // -------------------------------------------------------------------------
  // getPressureNetworkInfo
  // -------------------------------------------------------------------------

  public static Task<object?> GetPressureNetworkInfoAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var network = FindPressureNetworkByName(civilDoc, transaction, name, OpenMode.ForRead);

      var pipes = GetChildObjectIds(network, "GetPipeIds", "PipeIds", "Pipes")
        .Select(id => ToPressurePipeData(CivilObjectUtils.GetRequiredObject<AcDbObject>(transaction, id, OpenMode.ForRead)))
        .ToList();

      var fittings = GetChildObjectIds(network, "GetFittingIds", "FittingIds", "Fittings")
        .Select(id => ToPressureFittingData(CivilObjectUtils.GetRequiredObject<AcDbObject>(transaction, id, OpenMode.ForRead)))
        .ToList();

      var appurtenances = GetChildObjectIds(network, "GetAppurtenanceIds", "AppurtenanceIds", "Appurtenances")
        .Select(id => ToPressureAppurtenanceData(CivilObjectUtils.GetRequiredObject<AcDbObject>(transaction, id, OpenMode.ForRead)))
        .ToList();

      return new Dictionary<string, object?>
      {
        ["name"] = CivilObjectUtils.GetName(network) ?? name,
        ["handle"] = CivilObjectUtils.GetHandle(network),
        ["partsList"] = ResolveObjectName(transaction, GetAnyObjectId(network, "PartsListId", "CatalogId")),
        ["pipes"] = pipes,
        ["fittings"] = fittings,
        ["appurtenances"] = appurtenances,
      };
    });
  }

  // -------------------------------------------------------------------------
  // createPressureNetwork
  // -------------------------------------------------------------------------

  public static Task<object?> CreatePressureNetworkAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    var partsListName = PluginRuntime.GetRequiredString(parameters, "partsList");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var networkId = CreatePressureNetwork(database, name);
      var network = CivilObjectUtils.GetRequiredObject<PressurePipeNetwork>(transaction, networkId, OpenMode.ForWrite);

      // Layer
      var layer = PluginRuntime.GetOptionalString(parameters, "layer");
      if (!string.IsNullOrWhiteSpace(layer))
      {
        network.Layer = layer;
      }

      // Parts list
      var partsListId = FindPressurePartsListId(civilDoc, transaction, partsListName);
      network.PartsListId = partsListId;

      // Reference surface
      var referenceSurface = PluginRuntime.GetOptionalString(parameters, "referenceSurface");
      if (!string.IsNullOrWhiteSpace(referenceSurface))
      {
        var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, referenceSurface!, OpenMode.ForRead);
        network.ReferenceSurfaceId = surface.ObjectId;
      }

      // Reference alignment
      var referenceAlignment = PluginRuntime.GetOptionalString(parameters, "referenceAlignment");
      if (!string.IsNullOrWhiteSpace(referenceAlignment))
      {
        var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, referenceAlignment!);
        network.ReferenceAlignmentId = alignment.ObjectId;
      }

      return new Dictionary<string, object?>
      {
        ["name"] = CivilObjectUtils.GetName(network) ?? name,
        ["handle"] = CivilObjectUtils.GetHandle(network),
        ["partsList"] = partsListName,
        ["created"] = true,
      };
    });
  }

  // -------------------------------------------------------------------------
  // deletePressureNetwork
  // -------------------------------------------------------------------------

  public static Task<object?> DeletePressureNetworkAsync(JsonObject? parameters)
  {
    var name = PluginRuntime.GetRequiredString(parameters, "name");
    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var network = FindPressureNetworkByName(civilDoc, transaction, name, OpenMode.ForWrite);
      network.Erase();
      return new Dictionary<string, object?> { ["deleted"] = true, ["name"] = name };
    });
  }

  // -------------------------------------------------------------------------
  // assignPressurePartsList
  // -------------------------------------------------------------------------

  public static Task<object?> AssignPressurePartsListAsync(JsonObject? parameters)
  {
    var networkName = PluginRuntime.GetRequiredString(parameters, "networkName");
    var partsListName = PluginRuntime.GetRequiredString(parameters, "partsList");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var network = FindPressureNetworkByName(civilDoc, transaction, networkName, OpenMode.ForWrite);
      var partsListId = FindPressurePartsListId(civilDoc, transaction, partsListName);
      ((PressurePipeNetwork)network).PartsListId = partsListId;

      return new Dictionary<string, object?>
      {
        ["networkName"] = networkName,
        ["partsList"] = partsListName,
        ["assigned"] = true,
      };
    });
  }

  // -------------------------------------------------------------------------
  // setPressureNetworkCover
  // -------------------------------------------------------------------------

  public static Task<object?> SetPressureNetworkCoverAsync(JsonObject? parameters)
  {
    var networkName = PluginRuntime.GetRequiredString(parameters, "networkName");
    var minCover = PluginRuntime.GetRequiredDouble(parameters, "minCoverDepth");
    var maxCover = PluginRuntime.GetOptionalDouble(parameters, "maxCoverDepth");

    throw new JsonRpcDispatchException(
      "CIVIL3D.API_ERROR",
      "Civil 3D 2026 PressurePipeNetwork does not expose network-level minimum or maximum cover setters. No pipe elevations were changed; apply reviewed cover criteria through a pipe-run workflow.");
  }

  // -------------------------------------------------------------------------
  // validatePressureNetwork
  // -------------------------------------------------------------------------

  public static Task<object?> ValidatePressureNetworkAsync(JsonObject? parameters)
  {
    var networkName = PluginRuntime.GetRequiredString(parameters, "networkName");
    // No default cover: a missing criterion must not turn into a false "valid" (the reason the old stub refused).
    var minCover = PluginRuntime.GetOptionalDouble(parameters, "minCoverDepth");
    var maxCover = PluginRuntime.GetOptionalDouble(parameters, "maxCoverDepth");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var network = FindPressureNetworkByName(civilDoc, transaction, networkName, OpenMode.ForRead);
      var errors = new List<Dictionary<string, object?>>();
      var warnings = new List<Dictionary<string, object?>>();
      void Issue(List<Dictionary<string, object?>> list, string part, string check, string message) =>
        list.Add(new Dictionary<string, object?> { ["part"] = part, ["check"] = check, ["message"] = message });

      var parts = AllPressurePartIds(network).Select(id => CivilObjectUtils.GetRequiredObject<PressurePart>(transaction, id, OpenMode.ForRead)).ToList();
      var openEnds = 0;
      foreach (var part in parts)
      {
        var ports = ReadConnections(part);
        var connected = ports.Count(port => !port.ConnectedId.IsNull);
        if (ports.Count > 0 && connected == 0)
          Issue(errors, part.Name, "isolated", $"'{part.Name}' is not connected to anything.");
        foreach (var port in ports.Where(port => port.ConnectedId.IsNull))
        {
          openEnds++;
          // A pipe end is a legitimate network extremity; an open fitting/appurtenance port usually is a missing pipe.
          if (part is PressurePipe)
            Issue(warnings, part.Name, "open_end", $"'{part.Name}' {(port.Index == 0 ? "start" : "end")} is open (network end, or a missing connection).");
          else
            Issue(errors, part.Name, "open_port", $"'{part.Name}' port {port.Index} is open: connect a pipe or cap it.");
        }

        if (part is PressurePipe pipe && (minCover.HasValue || maxCover.HasValue))
        {
          var cover = GetAnyDouble(pipe, "MinimumCover", "CoverDepth", "Cover", "MinCover");
          if (!cover.HasValue)
            Issue(warnings, pipe.Name, "cover", $"'{pipe.Name}' has no cover value (no reference surface?).");
          else if (minCover.HasValue && cover.Value < minCover.Value - 1e-6)
            Issue(errors, pipe.Name, "cover", $"'{pipe.Name}' cover {cover.Value:0.###} < minimum {minCover.Value:0.###}.");
          else if (maxCover.HasValue && cover.Value > maxCover.Value + 1e-6)
            Issue(errors, pipe.Name, "cover", $"'{pipe.Name}' cover {cover.Value:0.###} > maximum {maxCover.Value:0.###}.");
        }
      }

      return new Dictionary<string, object?>
      {
        ["networkName"] = networkName,
        ["valid"] = errors.Count == 0,
        ["partCount"] = parts.Count,
        ["openEnds"] = openEnds,
        ["coverChecked"] = minCover.HasValue || maxCover.HasValue,
        ["errors"] = errors,
        ["warnings"] = warnings,
      };
    });
  }

  // -------------------------------------------------------------------------
  // exportPressureNetwork
  // -------------------------------------------------------------------------

  public static Task<object?> ExportPressureNetworkAsync(JsonObject? parameters)
  {
    var networkName = PluginRuntime.GetRequiredString(parameters, "networkName");
    var includeCoordinates = parameters?["includeCoordinates"]?.GetValue<bool>() ?? true;

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var network = FindPressureNetworkByName(civilDoc, transaction, networkName, OpenMode.ForRead);

      var pipes = GetChildObjectIds(network, "GetPipeIds", "PipeIds", "Pipes")
        .Select(id => ExportPressurePipe(CivilObjectUtils.GetRequiredObject<AcDbObject>(transaction, id, OpenMode.ForRead), includeCoordinates))
        .ToList();

      var fittings = GetChildObjectIds(network, "GetFittingIds", "FittingIds", "Fittings")
        .Select(id => ExportPressureFitting(CivilObjectUtils.GetRequiredObject<AcDbObject>(transaction, id, OpenMode.ForRead), includeCoordinates))
        .ToList();

      var appurtenances = GetChildObjectIds(network, "GetAppurtenanceIds", "AppurtenanceIds", "Appurtenances")
        .Select(id => ExportPressureAppurtenance(CivilObjectUtils.GetRequiredObject<AcDbObject>(transaction, id, OpenMode.ForRead), includeCoordinates))
        .ToList();

      return new Dictionary<string, object?>
      {
        ["networkName"] = networkName,
        ["handle"] = CivilObjectUtils.GetHandle(network),
        ["partsList"] = ResolveObjectName(transaction, GetAnyObjectId(network, "PartsListId", "CatalogId")),
        ["pipes"] = pipes,
        ["fittings"] = fittings,
        ["appurtenances"] = appurtenances,
        ["exportedAt"] = DateTime.UtcNow.ToString("O"),
      };
    });
  }

  // -------------------------------------------------------------------------
  // connectPressureNetworks
  // -------------------------------------------------------------------------

  public static Task<object?> ConnectPressureNetworksAsync(JsonObject? parameters)
  {
    _ = PluginRuntime.GetRequiredString(parameters, "targetNetwork");
    _ = PluginRuntime.GetRequiredString(parameters, "sourceNetwork");
    throw new JsonRpcDispatchException(
      "CIVIL3D.API_ERROR",
      "Civil 3D 2026 does not expose a managed pressure-network merge operation. Component NetworkId values are read-only and were not reassigned; neither network was changed.");
  }

  // -------------------------------------------------------------------------
  // addPressurePipe
  // -------------------------------------------------------------------------

  public static Task<object?> AddPressurePipeAsync(JsonObject? parameters)
  {
    var networkName = PluginRuntime.GetRequiredString(parameters, "networkName");
    var partName = PluginRuntime.GetRequiredString(parameters, "partName");
    var startPoint = ReadPoint(parameters, "startPoint")
      ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "startPoint is required; an origin point will not be assumed.");
    var endPoint = ReadPoint(parameters, "endPoint")
      ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "endPoint is required; a unit-length pipe will not be fabricated.");
    var diameter = PluginRuntime.GetOptionalDouble(parameters, "diameter");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var network = FindPressureNetworkByName(civilDoc, transaction, networkName, OpenMode.ForWrite);
      var createdId = AddPressurePipeToNetwork(network, transaction, partName, startPoint, endPoint, diameter);
      var pipe = CivilObjectUtils.GetRequiredObject<AcDbObject>(transaction, createdId, OpenMode.ForRead);

      return new Dictionary<string, object?>
      {
        ["networkName"] = networkName,
        ["pipe"] = ToPressurePipeData(pipe),
        ["added"] = true,
      };
    });
  }

  // -------------------------------------------------------------------------
  // getPressurePipeProperties
  // -------------------------------------------------------------------------

  public static Task<object?> GetPressurePipePropertiesAsync(JsonObject? parameters)
  {
    var networkName = PluginRuntime.GetRequiredString(parameters, "networkName");
    var pipeName = PluginRuntime.GetRequiredString(parameters, "pipeName");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var network = FindPressureNetworkByName(civilDoc, transaction, networkName, OpenMode.ForRead);
      var pipe = FindPressureComponentByName(network, transaction, pipeName, "GetPipeIds", "PipeIds", "Pipes");
      var data = ToPressurePipeData(pipe);
      data["connections"] = DescribeConnections((PressurePart)pipe, transaction);
      return data;
    });
  }

  // -------------------------------------------------------------------------
  // resizePressurePipe
  // -------------------------------------------------------------------------

  public static Task<object?> ResizePressurePipeAsync(JsonObject? parameters)
  {
    var networkName = PluginRuntime.GetRequiredString(parameters, "networkName");
    var pipeName = PluginRuntime.GetRequiredString(parameters, "pipeName");
    var newPartName = PluginRuntime.GetRequiredString(parameters, "newPartName");
    var newDiameter = PluginRuntime.GetOptionalDouble(parameters, "newDiameter");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var network = (PressurePipeNetwork)FindPressureNetworkByName(civilDoc, transaction, networkName, OpenMode.ForRead);
      var pipe = (PressurePipe)FindPressureComponentByName(network, transaction, pipeName, "GetPipeIds", "PipeIds", "Pipes");
      var before = ToPressurePipeData(pipe);
      var size = FindPressurePart(transaction, network.PartsListId, newPartName, PressurePartType.PressurePipe);
      pipe.UpgradeOpen();
      try
      {
        pipe.SwapPartSize(size);
      }
      catch (Exception exception)
      {
        throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", $"Swapping '{pipeName}' to '{newPartName}' failed: {exception.Message} The pipe was not changed.");
      }
      var after = ToPressurePipeData(pipe);
      if (newDiameter.HasValue && after["diameter"] is double actual && Math.Abs(actual - newDiameter.Value) > 1.0e-6)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Catalog part '{newPartName}' has diameter {actual}, not the requested {newDiameter.Value}. The pipe was not changed.");

      return new Dictionary<string, object?>
      {
        ["networkName"] = networkName,
        ["before"] = before,
        ["pipe"] = after,
        ["resized"] = true,
      };
    });
  }

  // -------------------------------------------------------------------------
  // connect / disconnect / rename pressure parts
  // -------------------------------------------------------------------------

  // Connects one port of a pipe, fitting or appurtenance to one end of a pipe. Ports left out are chosen by
  // proximity: the part's first open port nearest the pipe, and the pipe end (0 start, 1 end) nearest that port.
  public static Task<object?> ConnectPressurePartsAsync(JsonObject? parameters)
  {
    var networkName = PluginRuntime.GetRequiredString(parameters, "networkName");
    var partName = PluginRuntime.GetRequiredString(parameters, "partName");
    var pipeName = PluginRuntime.GetRequiredString(parameters, "pipeName");
    var partPort = PluginRuntime.GetOptionalInt(parameters, "partPort");
    var pipePort = PluginRuntime.GetOptionalInt(parameters, "pipePort");
    if (string.Equals(partName, pipeName, StringComparison.OrdinalIgnoreCase))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "partName and pipeName are the same part; a part cannot connect to itself.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var network = FindPressureNetworkByName(civilDoc, transaction, networkName, OpenMode.ForRead);
      var part = FindAnyPressurePart(network, transaction, partName);
      var pipe = (PressurePipe)FindPressureComponentByName(network, transaction, pipeName, "GetPipeIds", "PipeIds", "Pipes");
      var partPorts = ReadConnections(part);
      var pipePorts = ReadConnections(pipe);

      var chosenPartPort = partPort ?? NearestOpenPort(partPorts, pipePorts.Select(port => port.Position), part.Name);
      CheckPort(partPorts, chosenPartPort, part.Name);
      var chosenPipePort = pipePort ?? NearestOpenPort(pipePorts, new[] { partPorts[chosenPartPort].Position }, pipe.Name);
      CheckPort(pipePorts, chosenPipePort, pipe.Name);
      var gap = partPorts[chosenPartPort].Position.DistanceTo(pipePorts[chosenPipePort].Position);

      part.UpgradeOpen();
      try
      {
        part.ConnectToPipe(chosenPartPort, pipe.ObjectId, chosenPipePort);
      }
      catch (Exception exception)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.API_ERROR",
          $"Connecting '{part.Name}' port {chosenPartPort} to '{pipe.Name}' port {chosenPipePort} failed: {exception.Message} Nothing was connected.");
      }

      return new Dictionary<string, object?>
      {
        ["networkName"] = networkName,
        ["part"] = part.Name,
        ["partPort"] = chosenPartPort,
        ["pipe"] = pipe.Name,
        ["pipePort"] = chosenPipePort,
        ["pipeEnd"] = chosenPipePort == 0 ? "start" : "end",
        ["gapBefore"] = Math.Round(gap, 4),
        ["connections"] = DescribeConnections(part, transaction),
        ["connected"] = true,
      };
    });
  }

  public static Task<object?> DisconnectPressurePartAsync(JsonObject? parameters)
  {
    var networkName = PluginRuntime.GetRequiredString(parameters, "networkName");
    var partName = PluginRuntime.GetRequiredString(parameters, "partName");
    var port = PluginRuntime.GetOptionalInt(parameters, "port");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var network = FindPressureNetworkByName(civilDoc, transaction, networkName, OpenMode.ForRead);
      var part = FindAnyPressurePart(network, transaction, partName);
      var ports = ReadConnections(part);
      var targets = port.HasValue ? new List<int> { port.Value } : ports.Where(entry => !entry.ConnectedId.IsNull).Select(entry => entry.Index).ToList();
      foreach (var index in targets)
        if (index < 0 || index >= ports.Count)
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"'{part.Name}' has ports 0..{ports.Count - 1}; port {index} does not exist. Nothing was disconnected.");

      part.UpgradeOpen();
      var disconnected = new List<int>();
      foreach (var index in targets)
      {
        if (ports[index].ConnectedId.IsNull) continue;
        part.DisconnectAt(index);
        disconnected.Add(index);
      }

      return new Dictionary<string, object?>
      {
        ["networkName"] = networkName,
        ["part"] = part.Name,
        ["disconnectedPorts"] = disconnected,
        ["connections"] = DescribeConnections(part, transaction),
      };
    });
  }

  public static Task<object?> RenamePressurePartAsync(JsonObject? parameters)
  {
    var networkName = PluginRuntime.GetRequiredString(parameters, "networkName");
    var partName = PluginRuntime.GetRequiredString(parameters, "partName");
    var newName = PluginRuntime.GetRequiredString(parameters, "newName").Trim();
    if (newName.Length == 0)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "newName cannot be empty.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var network = FindPressureNetworkByName(civilDoc, transaction, networkName, OpenMode.ForRead);
      var part = FindAnyPressurePart(network, transaction, partName);
      var clash = AllPressurePartIds(network)
        .Where(id => id != part.ObjectId)
        .Select(id => CivilObjectUtils.GetName(transaction.GetObject(id, OpenMode.ForRead)))
        .FirstOrDefault(name => string.Equals(name, newName, StringComparison.OrdinalIgnoreCase));
      if (clash != null)
        throw new JsonRpcDispatchException("CIVIL3D.CONFLICT", $"Network '{networkName}' already has a part named '{clash}'. Nothing was renamed.");

      var oldName = part.Name;
      part.UpgradeOpen();
      // PressurePart re-declares Name read-only; the setter lives on the Civil Entity base.
      ((Autodesk.Civil.DatabaseServices.Entity)part).Name = newName;

      return new Dictionary<string, object?>
      {
        ["networkName"] = networkName,
        ["oldName"] = oldName,
        ["name"] = part.Name,
        ["renamed"] = true,
      };
    });
  }

  private sealed record PortInfo(int Index, Point3d Position, ObjectId ConnectedId, int ConnectedIndex);

  private static List<PortInfo> ReadConnections(PressurePart part)
  {
    var ports = new List<PortInfo>();
    for (var index = 0; index < part.ConnectionCount; index++)
    {
      using var connection = part.GetConnectionAt(index);
      var position = connection.Position;
      // An open pipe port reports a meaningless position (seen 11 km off); its ends are port 0 = start, 1 = end.
      if (part is PressurePipe && index < 2)
        position = GetPointProperty(part, index == 0 ? "StartPoint" : "EndPoint") ?? position;
      ports.Add(new PortInfo(index, position, connection.ConnectedId, connection.ConnectedIndex));
    }
    return ports;
  }

  private static List<Dictionary<string, object?>> DescribeConnections(PressurePart part, Transaction transaction) =>
    ReadConnections(part).Select(port => new Dictionary<string, object?>
    {
      ["port"] = port.Index,
      ["position"] = new Dictionary<string, object?> { ["x"] = port.Position.X, ["y"] = port.Position.Y, ["z"] = port.Position.Z },
      ["connectedTo"] = port.ConnectedId.IsNull ? null : ResolveObjectName(transaction, port.ConnectedId),
      ["connectedPort"] = port.ConnectedId.IsNull ? null : port.ConnectedIndex,
    }).ToList();

  private static int NearestOpenPort(List<PortInfo> ports, IEnumerable<Point3d> targets, string partName)
  {
    var targetList = targets.ToList();
    var open = ports.Where(port => port.ConnectedId.IsNull).ToList();
    if (open.Count == 0)
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"Every port of '{partName}' is already connected; disconnect one first (pressure disconnect) or pass the port. Nothing was connected.");
    double Distance(PortInfo port) => targetList.Count == 0 ? 0 : targetList.Min(target => port.Position.DistanceTo(target));
    var nearest = open.Min(Distance);
    // Near-ties go to the lowest port: on a tee, the run (0/1) wins over the branch (2) when all sit a few mm apart.
    return open.Where(port => Distance(port) <= nearest * 1.1 + 1e-3).Min(port => port.Index);
  }

  private static void CheckPort(List<PortInfo> ports, int index, string partName)
  {
    if (index < 0 || index >= ports.Count)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"'{partName}' has ports 0..{ports.Count - 1}; port {index} does not exist. Nothing was connected.");
  }

  private static IEnumerable<ObjectId> AllPressurePartIds(AcDbObject network) =>
    GetChildObjectIds(network, "GetPipeIds", "PipeIds", "Pipes")
      .Concat(GetChildObjectIds(network, "GetFittingIds", "FittingIds", "Fittings"))
      .Concat(GetChildObjectIds(network, "GetAppurtenanceIds", "AppurtenanceIds", "Appurtenances"));

  private static PressurePart FindAnyPressurePart(AcDbObject network, Transaction transaction, string partName)
  {
    var names = new List<string>();
    foreach (var id in AllPressurePartIds(network))
    {
      var part = CivilObjectUtils.GetRequiredObject<PressurePart>(transaction, id, OpenMode.ForRead);
      if (string.Equals(part.Name, partName, StringComparison.OrdinalIgnoreCase)) return part;
      names.Add(part.Name);
    }
    throw ResponseShapes.NotFound($"Part of pressure network '{CivilObjectUtils.GetName(network)}'", partName, names);
  }

  // -------------------------------------------------------------------------
  // addPressureFitting
  // -------------------------------------------------------------------------

  public static Task<object?> AddPressureFittingAsync(JsonObject? parameters)
  {
    var networkName = PluginRuntime.GetRequiredString(parameters, "networkName");
    var partName = PluginRuntime.GetRequiredString(parameters, "partName");
    var position = ReadPoint(parameters, "position")
      ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "position is required; drawing origin will not be assumed.");
    var rotation = PluginRuntime.GetOptionalDouble(parameters, "rotation") ?? 0.0;
    if (Math.Abs(rotation) > 1.0e-12)
      throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", "Civil 3D 2026 AddFitting does not accept a rotation. No fitting was created.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var network = FindPressureNetworkByName(civilDoc, transaction, networkName, OpenMode.ForWrite);
      var createdId = AddPressureComponentToNetwork(network, transaction, partName, position, rotation, isFitting: true);
      var fitting = CivilObjectUtils.GetRequiredObject<AcDbObject>(transaction, createdId, OpenMode.ForRead);

      return new Dictionary<string, object?>
      {
        ["networkName"] = networkName,
        ["fitting"] = ToPressureFittingData(fitting),
        ["added"] = true,
      };
    });
  }

  // -------------------------------------------------------------------------
  // getPressureFittingProperties
  // -------------------------------------------------------------------------

  public static Task<object?> GetPressureFittingPropertiesAsync(JsonObject? parameters)
  {
    var networkName = PluginRuntime.GetRequiredString(parameters, "networkName");
    var fittingName = PluginRuntime.GetRequiredString(parameters, "fittingName");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var network = FindPressureNetworkByName(civilDoc, transaction, networkName, OpenMode.ForRead);
      var fitting = FindPressureComponentByName(network, transaction, fittingName, "GetFittingIds", "FittingIds", "Fittings");
      var data = ToPressureFittingData(fitting);
      data["connections"] = DescribeConnections((PressurePart)fitting, transaction);
      return data;
    });
  }

  // -------------------------------------------------------------------------
  // addPressureAppurtenance
  // -------------------------------------------------------------------------

  public static Task<object?> AddPressureAppurtenanceAsync(JsonObject? parameters)
  {
    var networkName = PluginRuntime.GetRequiredString(parameters, "networkName");
    var partName = PluginRuntime.GetRequiredString(parameters, "partName");
    var position = ReadPoint(parameters, "position")
      ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "position is required unless a future pipe-insertion workflow explicitly derives it.");
    var rotation = PluginRuntime.GetOptionalDouble(parameters, "rotation") ?? 0.0;
    if (Math.Abs(rotation) > 1.0e-12)
      throw new JsonRpcDispatchException("CIVIL3D.API_ERROR", "Civil 3D 2026 AddAppurtenance does not accept a rotation. No appurtenance was created.");
    var onPipeName = PluginRuntime.GetOptionalString(parameters, "onPipeName");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var network = FindPressureNetworkByName(civilDoc, transaction, networkName, OpenMode.ForWrite);

      // If onPipeName specified, find the pipe and snap position to its midpoint
      if (!string.IsNullOrWhiteSpace(onPipeName))
      {
        try
        {
          var pipe = FindPressureComponentByName(network, transaction, onPipeName!, "GetPipeIds", "PipeIds", "Pipes");
          var sp = GetPointProperty(pipe, "StartPoint", "PointAtStart");
          var ep = GetPointProperty(pipe, "EndPoint", "PointAtEnd");
          if (sp.HasValue && ep.HasValue)
          {
            position = new Point3d(
              (sp.Value.X + ep.Value.X) / 2,
              (sp.Value.Y + ep.Value.Y) / 2,
              (sp.Value.Z + ep.Value.Z) / 2
            );
          }
        }
        catch
        {
          // Non-fatal - use provided position
        }
      }

      var createdId = AddPressureComponentToNetwork(network, transaction, partName, position, rotation, isFitting: false);
      var app = CivilObjectUtils.GetRequiredObject<AcDbObject>(transaction, createdId, OpenMode.ForRead);

      return new Dictionary<string, object?>
      {
        ["networkName"] = networkName,
        ["appurtenance"] = ToPressureAppurtenanceData(app),
        ["added"] = true,
      };
    });
  }

  // =========================================================================
  // Private helpers
  // =========================================================================

  private static IEnumerable<AcDbObject> EnumeratePressureNetworks(object civilDoc, Transaction transaction, OpenMode openMode)
  {
    foreach (var objectId in GetPressureNetworkIds(civilDoc))
    {
      yield return CivilObjectUtils.GetRequiredObject<AcDbObject>(transaction, objectId, openMode);
    }
  }

  private static IEnumerable<ObjectId> GetPressureNetworkIds(object civilDoc)
  {
    if (civilDoc is CivilDocument typedDocument)
    {
      foreach (ObjectId objectId in typedDocument.GetPressurePipeNetworkIds())
      {
        if (objectId != ObjectId.Null)
          yield return objectId;
      }
      yield break;
    }

    var candidates = new object?[]
    {
      CivilObjectUtils.InvokeMethod(civilDoc, "GetPressureNetworkIds"),
      GetNamedMember(civilDoc, "PressureNetworkCollection"),
      GetNamedMember(civilDoc, "PressureNetworks"),
    };

    foreach (var candidate in candidates)
    {
      foreach (var objectId in ToObjectIdsFlexible(candidate))
      {
        if (objectId != ObjectId.Null)
        {
          yield return objectId;
        }
      }
    }
  }

  private static AcDbObject FindPressureNetworkByName(object civilDoc, Transaction transaction, string name, OpenMode openMode)
  {
    foreach (var network in EnumeratePressureNetworks(civilDoc, transaction, OpenMode.ForRead))
    {
      if (!string.Equals(CivilObjectUtils.GetName(network), name, StringComparison.OrdinalIgnoreCase))
      {
        continue;
      }

      if (openMode == OpenMode.ForWrite)
      {
        return CivilObjectUtils.GetRequiredObject<AcDbObject>(transaction, network.ObjectId, OpenMode.ForWrite);
      }

      return network;
    }

    throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Pressure network '{name}' was not found.");
  }

  private static AcDbObject FindPressureComponentByName(
    AcDbObject network,
    Transaction transaction,
    string componentName,
    params string[] idMethods)
  {
    foreach (var objectId in GetChildObjectIds(network, idMethods))
    {
      var component = CivilObjectUtils.GetRequiredObject<AcDbObject>(transaction, objectId, OpenMode.ForRead);
      if (string.Equals(CivilObjectUtils.GetName(component), componentName, StringComparison.OrdinalIgnoreCase))
      {
        return component;
      }
    }

    throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND",
      $"Component '{componentName}' was not found in network '{CivilObjectUtils.GetName(network)}'.");
  }

  private static Dictionary<string, object?> ToPressureNetworkSummary(AcDbObject network, Transaction transaction)
  {
    var pipeIds = GetChildObjectIds(network, "GetPipeIds", "PipeIds", "Pipes").ToList();
    var fittingIds = GetChildObjectIds(network, "GetFittingIds", "FittingIds", "Fittings").ToList();
    var appIds = GetChildObjectIds(network, "GetAppurtenanceIds", "AppurtenanceIds", "Appurtenances").ToList();

    return new Dictionary<string, object?>
    {
      ["name"] = CivilObjectUtils.GetName(network) ?? string.Empty,
      ["handle"] = CivilObjectUtils.GetHandle(network),
      ["pipeCount"] = pipeIds.Count,
      ["fittingCount"] = fittingIds.Count,
      ["appurtenanceCount"] = appIds.Count,
      ["partsList"] = ResolveObjectName(transaction, GetAnyObjectId(network, "PartsListId", "CatalogId")),
    };
  }

  private static Dictionary<string, object?> ToPressurePipeData(AcDbObject pipe)
  {
    var sp = GetPointProperty(pipe, "StartPoint", "PointAtStart");
    var ep = GetPointProperty(pipe, "EndPoint", "PointAtEnd");

    return new Dictionary<string, object?>
    {
      ["name"] = CivilObjectUtils.GetName(pipe) ?? string.Empty,
      ["handle"] = CivilObjectUtils.GetHandle(pipe),
      ["diameter"] = GetAnyDouble(pipe, "InnerDiameter", "InnerDiameterOrWidth", "Diameter"),
      ["length"] = GetAnyDouble(pipe, "Length3DCenterToCenter", "Length2DCenterToCenter", "Length3D", "Length2D", "Length"),
      ["material"] = GetAnyString(pipe, "PartDescription", "PartFamilyName", "Material") ?? string.Empty,
      ["startPoint"] = sp.HasValue ? new Dictionary<string, object?> { ["x"] = sp.Value.X, ["y"] = sp.Value.Y, ["z"] = sp.Value.Z } : null,
      ["endPoint"] = ep.HasValue ? new Dictionary<string, object?> { ["x"] = ep.Value.X, ["y"] = ep.Value.Y, ["z"] = ep.Value.Z } : null,
      ["coverDepth"] = GetAnyDouble(pipe, "MinimumCover", "CoverDepth", "Cover", "MinCover"),
    };
  }

  private static Dictionary<string, object?> ToPressureFittingData(AcDbObject fitting)
  {
    var pos = GetPointProperty(fitting, "Position", "Location", "CenterPoint");

    return new Dictionary<string, object?>
    {
      ["name"] = CivilObjectUtils.GetName(fitting) ?? string.Empty,
      ["handle"] = CivilObjectUtils.GetHandle(fitting),
      ["type"] = GetAnyString(fitting, "FittingType", "PartType", "PartDescription") ?? fitting.GetType().Name,
      ["position"] = pos.HasValue ? new Dictionary<string, object?> { ["x"] = pos.Value.X, ["y"] = pos.Value.Y, ["z"] = pos.Value.Z } : null,
      ["partSize"] = GetAnyString(fitting, "PartSize", "SizeName", "PartFamilyName"),
    };
  }

  private static Dictionary<string, object?> ToPressureAppurtenanceData(AcDbObject app)
  {
    var pos = GetPointProperty(app, "Position", "Location", "CenterPoint");

    return new Dictionary<string, object?>
    {
      ["name"] = CivilObjectUtils.GetName(app) ?? string.Empty,
      ["handle"] = CivilObjectUtils.GetHandle(app),
      ["type"] = GetAnyString(app, "AppurtenanceType", "PartType", "PartDescription") ?? app.GetType().Name,
      ["position"] = pos.HasValue ? new Dictionary<string, object?> { ["x"] = pos.Value.X, ["y"] = pos.Value.Y, ["z"] = pos.Value.Z } : null,
      ["partSize"] = GetAnyString(app, "PartSize", "SizeName", "PartFamilyName"),
    };
  }

  private static Dictionary<string, object?> ExportPressurePipe(AcDbObject pipe, bool includeCoords)
  {
    var data = ToPressurePipeData(pipe);
    if (!includeCoords)
    {
      data.Remove("startPoint");
      data.Remove("endPoint");
    }

    return data;
  }

  private static Dictionary<string, object?> ExportPressureFitting(AcDbObject fitting, bool includeCoords)
  {
    var data = ToPressureFittingData(fitting);
    if (!includeCoords)
    {
      data.Remove("position");
    }

    return data;
  }

  private static Dictionary<string, object?> ExportPressureAppurtenance(AcDbObject app, bool includeCoords)
  {
    var data = ToPressureAppurtenanceData(app);
    if (!includeCoords)
    {
      data.Remove("position");
    }

    return data;
  }

  private static ObjectId CreatePressureNetwork(Database database, string name)
    => PressurePipeNetwork.Create(database, name);

  private static ObjectId AddPressurePipeToNetwork(AcDbObject network, Transaction transaction, string partName, Point3d startPoint, Point3d endPoint, double? diameter)
  {
    var pressureNetwork = (PressurePipeNetwork)network;
    var part = FindPressurePart(transaction, pressureNetwork.PartsListId, partName, PressurePartType.PressurePipe);
    var id = pressureNetwork.AddLinePipe(new LineSegment3d(startPoint, endPoint), part);
    if (diameter.HasValue)
    {
      var created = CivilObjectUtils.GetRequiredObject<PressurePipe>(transaction, id, OpenMode.ForRead);
      var actualDiameter = GetAnyDouble(created, "InnerDiameter", "InnerDiameterOrWidth");
      if (!actualDiameter.HasValue || Math.Abs(actualDiameter.Value - diameter.Value) > 1.0e-6)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Catalog part '{partName}' does not match requested diameter {diameter.Value}. The pipe was not committed.");
    }
    return id;
  }

  private static ObjectId AddPressureComponentToNetwork(AcDbObject network, Transaction transaction, string partName, Point3d position, double rotation, bool isFitting)
  {
    _ = rotation;
    var pressureNetwork = (PressurePipeNetwork)network;
    var candidates = isFitting
      ? new[] { PressurePartType.Elbow, PressurePartType.Tee, PressurePartType.Wye, PressurePartType.Cross, PressurePartType.Cap, PressurePartType.Coupling, PressurePartType.Plug, PressurePartType.Reducer }
      : new[] { PressurePartType.Valve, PressurePartType.Pump, PressurePartType.Hydrant };
    var part = FindPressurePart(transaction, pressureNetwork.PartsListId, partName, candidates);
    return isFitting
      ? pressureNetwork.AddFitting(position, part)
      : pressureNetwork.AddAppurtenance(position, part);
  }

  private static ObjectId FindPressurePartsListId(object civilDoc, Transaction transaction, string partsListName)
  {
    var available = new List<string>();
    foreach (ObjectId objectId in ((CivilDocument)civilDoc).Styles.GetPressurePartLists())
    {
      var list = CivilObjectUtils.GetRequiredObject<PressurePartList>(transaction, objectId, OpenMode.ForRead);
      if (string.Equals(list.Name, partsListName, StringComparison.OrdinalIgnoreCase))
        return objectId;
      available.Add(list.Name);
    }

    throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND",
      $"Pressure parts list '{partsListName}' was not found. Available: {(available.Count == 0 ? "none (add one from the pressure catalog in Civil 3D)" : string.Join(", ", available))}.");
  }

  private static PressurePartSize FindPressurePart(
    Transaction transaction,
    ObjectId partsListId,
    string partName,
    params PressurePartType[] partTypes)
  {
    if (partsListId.IsNull)
      throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", "The pressure network does not have a pressure parts list assigned.");
    var partsList = CivilObjectUtils.GetRequiredObject<PressurePartList>(transaction, partsListId, OpenMode.ForRead);
    var available = new List<string>();
    foreach (var partType in partTypes)
    {
      foreach (var part in partsList.GetParts(partType))
      {
        if (!part.IsValid) continue;
        if (string.Equals(part.Description, partName, StringComparison.OrdinalIgnoreCase))
          return part;
        available.Add(part.Description);
      }
    }
    var shown = available.Distinct(StringComparer.OrdinalIgnoreCase).Take(40).ToList();
    throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND",
      $"Exact pressure part '{partName}' was not found in parts list '{partsList.Name}'. Available ({string.Join("/", partTypes)}): {(shown.Count == 0 ? "none" : string.Join("; ", shown))}{(available.Count > shown.Count ? "; …" : "")}.");
  }

  private static IEnumerable<ObjectId> GetChildObjectIds(object owner, params string[] memberNames)
  {
    // Members are aliases of the same collection (GetPipeIds / Pipes): stop at the first that yields ids, or each part repeats.
    foreach (var memberName in memberNames)
    {
      var value = CivilObjectUtils.InvokeMethod(owner, memberName) ?? GetNamedMember(owner, memberName);
      var ids = ToObjectIdsFlexible(value).Where(id => id != ObjectId.Null).Distinct().ToList();
      if (ids.Count == 0) continue;
      foreach (var id in ids) yield return id;
      yield break;
    }
  }

  private static IEnumerable<ObjectId> ToObjectIdsFlexible(object? value)
  {
    foreach (var id in CivilObjectUtils.ToObjectIds(value))
    {
      yield return id;
    }

    if (value is IEnumerable enumerable)
    {
      foreach (var item in enumerable)
      {
        if (item is ObjectId oid && oid != ObjectId.Null) { yield return oid; continue; }
        var itemId = GetAnyObjectId(item, "ObjectId", "Id");
        if (itemId != ObjectId.Null) yield return itemId;
      }
    }
  }

  private static IEnumerable<object> EnumerateObjects(object? collection)
  {
    if (collection is IEnumerable enumerable)
    {
      foreach (var item in enumerable)
      {
        if (item != null) yield return item;
      }
    }
  }

  private static object? GetNamedMember(object? value, string memberName)
  {
    return Civil3DCompatibility.GetPropertyValue(value, memberName)
      ?? Civil3DCompatibility.GetFieldValue(value, memberName);
  }

  private static string? ResolveObjectName(Transaction transaction, ObjectId objectId)
  {
    if (objectId == ObjectId.Null) return null;
    try { return CivilObjectUtils.GetName(transaction.GetObject(objectId, OpenMode.ForRead)); }
    catch { return null; }
  }

  private static ObjectId GetAnyObjectId(object? value, params string[] propertyNames)
  {
    foreach (var name in propertyNames)
    {
      var id = CivilObjectUtils.GetPropertyValue<ObjectId>(value, name);
      if (id != ObjectId.Null) return id;
    }

    return ObjectId.Null;
  }

  private static double? GetAnyDouble(object? value, params string[] propertyNames)
  {
    foreach (var name in propertyNames)
    {
      var v = CivilObjectUtils.GetPropertyValue<double?>(value, name);
      if (v.HasValue) return v.Value;
    }

    return null;
  }

  private static string? GetAnyString(object? value, params string[] propertyNames)
  {
    foreach (var name in propertyNames)
    {
      var v = CivilObjectUtils.GetStringProperty(value, name);
      if (!string.IsNullOrWhiteSpace(v)) return v;
    }

    return null;
  }

  private static Point3d? GetPointProperty(object? value, params string[] propertyNames)
  {
    foreach (var name in propertyNames)
    {
      var v = CivilObjectUtils.GetPropertyValue<Point3d?>(value, name);
      if (v.HasValue) return v.Value;
    }

    return null;
  }

  private static void TrySetObjectIdProperty(object target, ObjectId objectId, params string[] propertyNames)
  {
    if (objectId == ObjectId.Null) return;
    foreach (var name in propertyNames)
    {
      if (Civil3DCompatibility.TrySetProperty(target, name, objectId)) return;
    }
  }

  private static void TrySetDoubleProperty(object target, double value, params string[] propertyNames)
  {
    foreach (var name in propertyNames)
    {
      if (Civil3DCompatibility.TrySetProperty(target, name, value)) return;
    }
  }

  private static ObjectId ExtractObjectId(object? result, object?[] args)
  {
    if (result is ObjectId id && id != ObjectId.Null) return id;
    var rid = GetAnyObjectId(result, "ObjectId", "Id");
    if (rid != ObjectId.Null) return rid;
    foreach (var arg in args)
    {
      var aid = GetAnyObjectId(arg, "ObjectId", "Id");
      if (aid != ObjectId.Null) return aid;
    }

    return ObjectId.Null;
  }

  private static Point3d? ReadPoint(JsonObject? parameters, string paramName)
  {
    if (PluginRuntime.GetParameter(parameters, paramName) is not JsonObject node) return null;
    return new Point3d(
      node["x"]?.GetValue<double>() ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{paramName}.x is required."),
      node["y"]?.GetValue<double>() ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{paramName}.y is required."),
      node["z"]?.GetValue<double>() ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"{paramName}.z is required; elevation 0 will not be assumed.")
    );
  }
}
