using System.Collections;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using Autodesk.Civil.DataShortcuts;
using App = Autodesk.AutoCAD.ApplicationServices.Application;
using AcDbObject = Autodesk.AutoCAD.DatabaseServices.DBObject;
using CivilSurface = Autodesk.Civil.DatabaseServices.Surface;

namespace Civil3DMcpPlugin;

public static class DataShortcutCommands
{
  public static Task<object?> ListDataShortcutsAsync()
  {
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var incoming = new List<Dictionary<string, object?>>();
      var exportable = new List<Dictionary<string, object?>>();

      foreach (ObjectId objectId in civilDoc.GetSurfaceIds())
      {
        var surface = CivilObjectUtils.GetRequiredObject<CivilSurface>(transaction, objectId, OpenMode.ForRead);
        RegisterShortcutCandidate(surface, "surface", incoming, exportable);
      }

      foreach (ObjectId objectId in civilDoc.GetAlignmentIds())
      {
        var alignment = CivilObjectUtils.GetRequiredObject<Alignment>(transaction, objectId, OpenMode.ForRead);
        RegisterShortcutCandidate(alignment, "alignment", incoming, exportable);

        foreach (ObjectId profileId in alignment.GetProfileIds())
        {
          var profile = CivilObjectUtils.GetRequiredObject<Profile>(transaction, profileId, OpenMode.ForRead);
          RegisterShortcutCandidate(profile, "profile", incoming, exportable);
        }
      }

      foreach (var objectId in GetPipeNetworkIds(civilDoc))
      {
        var network = CivilObjectUtils.GetRequiredObject<AcDbObject>(transaction, objectId, OpenMode.ForRead);
        RegisterShortcutCandidate(network, "pipe_network", incoming, exportable);
      }

      foreach (var objectId in GetPressureNetworkIds(civilDoc))
      {
        var network = CivilObjectUtils.GetRequiredObject<AcDbObject>(transaction, objectId, OpenMode.ForRead);
        RegisterShortcutCandidate(network, "pressure_network", incoming, exportable);
      }

      foreach (ObjectId objectId in civilDoc.CorridorCollection)
      {
        var corridor = CivilObjectUtils.GetRequiredObject<Corridor>(transaction, objectId, OpenMode.ForRead);
        RegisterShortcutCandidate(corridor, "corridor", incoming, exportable);
      }

      return new Dictionary<string, object?>
      {
        ["incoming"] = incoming,
        ["exportable"] = exportable,
      };
    });
  }

  public static Task<object?> CreateDataShortcutAsync(JsonObject? parameters)
  {
    var objectType = PluginRuntime.GetRequiredString(parameters, "objectType");
    var objectName = PluginRuntime.GetRequiredString(parameters, "objectName");
    var description = PluginRuntime.GetOptionalString(parameters, "description");
    var projectFolder = PluginRuntime.GetOptionalString(parameters, "projectFolder");

    var entityType = ToEntityType(objectType);

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      if (string.IsNullOrWhiteSpace(database.Filename) || !File.Exists(database.Filename) || database.Filename.EndsWith(".dwt", StringComparison.OrdinalIgnoreCase))
      {
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Save the drawing as a .dwg before publishing data shortcuts from it.");
      }

      var api = Civil3DCompatibility.GetDataShortcutsType();
      if (!string.IsNullOrWhiteSpace(projectFolder))
      {
        SetCurrentProject(api, projectFolder);
      }

      var currentProject = Civil3DCompatibility.InvokeDataShortcuts(api, "GetCurrentProjectFolder", Type.EmptyTypes) as string;
      if (string.IsNullOrWhiteSpace(currentProject))
      {
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "No current Data Shortcuts project folder: pass projectFolder.");
      }

      if (!Path.IsPathRooted(currentProject))
      {
        currentProject = Path.Combine((string)Civil3DCompatibility.InvokeDataShortcuts(api, "GetWorkingFolder", Type.EmptyTypes)!, currentProject);
      }

      var createArgs = new object?[] { false };
      dynamic manager = Civil3DCompatibility.InvokeDataShortcuts(api, "CreateDataShortcutManager", new[] { typeof(bool).MakeByRefType() }, createArgs)
        ?? throw new JsonRpcDispatchException("CIVIL3D.TRANSACTION_FAILED", "DataShortcuts.CreateDataShortcutManager returned null.");
      try
      {
        if (!(bool)createArgs[0]!)
        {
          throw new JsonRpcDispatchException("CIVIL3D.TRANSACTION_FAILED", "Civil 3D could not create the data shortcut manager for the active drawing.");
        }

        var count = (int)manager.GetExportableItemsCount();
        var matchIndex = -1;
        var alreadyPublished = false;
        for (var index = 0; index < count; index++)
        {
          dynamic item = manager.GetExportableItemAt(index);
          if (string.Equals((string)item.Name, objectName, StringComparison.OrdinalIgnoreCase) && (DataShortcutEntityType)item.DSEntityType == entityType)
          {
            matchIndex = index;
            alreadyPublished = (bool)manager.IsItemAtIndexAlreadyPublished(index);
            break;
          }
        }

        if (matchIndex < 0)
        {
          throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"No exportable {objectType} named '{objectName}' in the active drawing.");
        }

        if (!alreadyPublished)
        {
          manager.SetSelectItemAtIndex(matchIndex, true);
          var saveArgs = new object?[] { manager };
          var saved = Civil3DCompatibility.InvokeDataShortcuts(api, "SaveDataShortcutManager", new[] { ((object)manager).GetType().MakeByRefType() }, saveArgs);
          if (saved is bool ok && !ok)
          {
            throw new JsonRpcDispatchException("CIVIL3D.TRANSACTION_FAILED", $"Civil 3D did not publish '{objectName}' to '{currentProject}'.");
          }
        }

        return new Dictionary<string, object?>
        {
          ["objectType"] = objectType,
          ["objectName"] = objectName,
          ["description"] = description,
          ["projectFolder"] = currentProject,
          ["sourceFilePath"] = database.Filename,
          ["status"] = alreadyPublished ? "already_published" : "published",
          ["dialogRequired"] = false,
        };
      }
      finally
      {
        manager.Dispose();
      }
    });
  }

  private static void SetCurrentProject(Type api, string projectFolder)
  {
    var full = FileBoundary.ResolveExportPath(projectFolder.TrimEnd('\\', '/'), overwrite: true);
    var workingFolder = Path.GetDirectoryName(full)
      ?? throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"projectFolder '{projectFolder}' has no parent folder.");
    Directory.CreateDirectory(workingFolder);
    Civil3DCompatibility.InvokeDataShortcuts(api, "SetWorkingFolder", new[] { typeof(string) }, workingFolder);
    var name = Path.GetFileName(full);
    if (Directory.Exists(full))
    {
      Civil3DCompatibility.InvokeDataShortcuts(api, "SetCurrentProjectFolder", new[] { typeof(string) }, name);
    }
    else
    {
      Civil3DCompatibility.InvokeDataShortcuts(api, "CreateProjectFolder", new[] { typeof(string), typeof(bool) }, name, true);
    }
  }

  private static DataShortcutEntityType ToEntityType(string objectType) => objectType.ToLowerInvariant() switch
  {
    "surface" => DataShortcutEntityType.Surface,
    "alignment" => DataShortcutEntityType.Alignment,
    "profile" => DataShortcutEntityType.Profile,
    "pipe_network" => DataShortcutEntityType.PipeNetwork,
    "pressure_network" => DataShortcutEntityType.PressurePipeNetwork,
    "corridor" => DataShortcutEntityType.Corridor,
    _ => throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Unsupported data shortcut object type '{objectType}'."),
  };

  // Creates a reference from a shortcut published in a Data Shortcuts project (DataShortcutManager). The old
  // version launched "CreateSurfaceReference"-style commands that do not exist in Civil 3D 2026.
  public static Task<object?> ReferenceDataShortcutAsync(JsonObject? parameters)
  {
    var projectFolder = PluginRuntime.GetRequiredString(parameters, "projectFolder");
    var shortcutName = PluginRuntime.GetRequiredString(parameters, "shortcutName");
    var shortcutType = PluginRuntime.GetRequiredString(parameters, "shortcutType");
    var layer = PluginRuntime.GetOptionalString(parameters, "layer");
    var entityType = ToEntityType(shortcutType);

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var api = Civil3DCompatibility.GetDataShortcutsType();
      SetCurrentProject(api, projectFolder);
      var createArgs = new object?[] { false };
      dynamic manager = Civil3DCompatibility.InvokeDataShortcuts(api, "CreateDataShortcutManager", new[] { typeof(bool).MakeByRefType() }, createArgs)
        ?? throw new JsonRpcDispatchException("CIVIL3D.TRANSACTION_FAILED", "DataShortcuts.CreateDataShortcutManager returned null.");
      try
      {
        if (!(bool)createArgs[0]!)
          throw new JsonRpcDispatchException("CIVIL3D.TRANSACTION_FAILED", "Civil 3D could not open the Data Shortcuts project.");

        var count = (int)manager.GetPublishedItemsCount();
        var names = new List<string>();
        var matchIndex = -1;
        for (var index = 0; index < count; index++)
        {
          dynamic item = manager.GetPublishedItemAt(index);
          var name = (string)item.Name;
          if ((DataShortcutEntityType)item.DSEntityType != entityType) continue;
          names.Add(name);
          if (string.Equals(name, shortcutName, StringComparison.OrdinalIgnoreCase)) { matchIndex = index; break; }
        }
        if (matchIndex < 0)
          throw ResponseShapes.NotFound($"Published {shortcutType} shortcut in {projectFolder}", shortcutName, names);

        var ids = manager.CreateReference(matchIndex, database) as ObjectIdCollection
          ?? throw new JsonRpcDispatchException("CIVIL3D.TRANSACTION_FAILED", $"Civil 3D did not reference {shortcutName}.");
        var created = new List<Dictionary<string, object?>>();
        foreach (ObjectId id in ids)
        {
          var obj = transaction.GetObject(id, OpenMode.ForWrite);
          if (!string.IsNullOrWhiteSpace(layer) && obj is Autodesk.AutoCAD.DatabaseServices.Entity entity)
            entity.LayerId = LookupUtils.GetLayerId(database, transaction, layer!);
          created.Add(new Dictionary<string, object?>
          {
            ["handle"] = obj.Handle.ToString(),
            ["objectClass"] = obj.GetType().Name,
            ["name"] = obj is Autodesk.Civil.DatabaseServices.Entity civilEntity ? civilEntity.Name : null,
          });
        }

        return new Dictionary<string, object?>
        {
          ["projectFolder"] = projectFolder,
          ["shortcutName"] = shortcutName,
          ["shortcutType"] = shortcutType,
          ["layer"] = layer,
          ["status"] = "created",
          ["dialogRequired"] = false,
          ["created"] = created,
        };
      }
      finally
      {
        manager.Dispose();
      }
    });
  }

  public static async Task<object?> SyncDataShortcutsAsync(JsonObject? parameters)
  {
    var projectFolder = PluginRuntime.GetOptionalString(parameters, "projectFolder");
    var shortcutNames = ParseStringArray(parameters, "shortcutNames");
    var dryRun = PluginRuntime.GetOptionalBool(parameters, "dryRun") ?? false;

    var inventory = await RequireDictionary(ListDataShortcutsAsync(), "listDataShortcuts");
    var incoming = inventory["incoming"] as List<Dictionary<string, object?>> ?? new List<Dictionary<string, object?>>();
    var staleReferences = incoming
      .Where(item => !(item["isSynced"] as bool? ?? false))
      .Where(item => shortcutNames.Count == 0 || shortcutNames.Contains(item["objectName"]?.ToString() ?? string.Empty, StringComparer.OrdinalIgnoreCase))
      .ToList();

    if (dryRun)
    {
      return new Dictionary<string, object?>
      {
        ["projectFolder"] = projectFolder,
        ["shortcutNames"] = shortcutNames,
        ["dryRun"] = true,
        ["staleReferenceCount"] = staleReferences.Count,
        ["wouldSynchronize"] = staleReferences,
      };
    }

    // SynchronizeReferences has no dialog: wait for it to end, then report what is still out of date.
    var completed = await CivilExecution.RunCommandAsync("AECCSYNCHRONIZEREFERENCES", "_.AeccSynchronizeReferences ", TimeSpan.FromSeconds(120));
    var after = await RequireDictionary(ListDataShortcutsAsync(), "listDataShortcuts");
    var stillStale = (after["incoming"] as List<Dictionary<string, object?>> ?? new List<Dictionary<string, object?>>())
      .Where(item => !(item["isSynced"] as bool? ?? false))
      .Where(item => shortcutNames.Count == 0 || shortcutNames.Contains(item["objectName"]?.ToString() ?? string.Empty, StringComparer.OrdinalIgnoreCase))
      .ToList();

    var notes = new List<string>();
    if (!string.IsNullOrWhiteSpace(projectFolder))
      notes.Add($"The requested project folder was '{projectFolder}'. Civil 3D sync scope still depends on the active Data Shortcuts project.");
    if (shortcutNames.Count > 0)
      notes.Add("SynchronizeReferences applies to every reference of the drawing; shortcutNames only filter the report.");

    return new Dictionary<string, object?>
    {
      ["projectFolder"] = projectFolder,
      ["shortcutNames"] = shortcutNames,
      ["dryRun"] = false,
      ["staleReferenceCount"] = staleReferences.Count,
      ["targetReferences"] = staleReferences,
      ["status"] = completed ? "completed" : "cancelled",
      ["stillOutOfDate"] = stillStale,
      ["synchronized"] = completed && stillStale.Count == 0,
      ["command"] = "AeccSynchronizeReferences",
      ["notes"] = notes,
    };
  }

  public static Task<object?> CreateDataShortcutReferenceAsync(JsonObject? parameters)
  {
    var sourceFilePath = FileBoundary.ResolveImportPath(PluginRuntime.GetRequiredString(parameters, "sourceFilePath"), ".dwg");
    var objectName = PluginRuntime.GetRequiredString(parameters, "objectName");
    var objectType = PluginRuntime.GetRequiredString(parameters, "objectType");
    var entityType = ToEntityType(objectType);

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var ids = Civil3DCompatibility.InvokeDataShortcuts(
        Civil3DCompatibility.GetDataShortcutsType(),
        "CreateReference",
        new[] { typeof(Database), typeof(string), typeof(string), typeof(DataShortcutEntityType) },
        database, sourceFilePath, objectName, entityType) as ObjectIdCollection
        ?? throw new JsonRpcDispatchException("CIVIL3D.TRANSACTION_FAILED", $"Civil 3D did not reference '{objectName}' from '{sourceFilePath}'.");

      var created = new List<Dictionary<string, object?>>();
      foreach (ObjectId id in ids)
      {
        var obj = transaction.GetObject(id, OpenMode.ForRead);
        created.Add(new Dictionary<string, object?>
        {
          ["handle"] = obj.Handle.ToString(),
          ["objectClass"] = obj.GetType().Name,
          ["name"] = obj is Autodesk.Civil.DatabaseServices.Entity civilEntity ? civilEntity.Name : null,
        });
      }

      return new Dictionary<string, object?>
      {
        ["sourceFilePath"] = sourceFilePath,
        ["objectName"] = objectName,
        ["objectType"] = objectType,
        ["status"] = "created",
        ["dialogRequired"] = false,
        ["created"] = created,
      };
    });
  }

  public static Task<object?> PromoteDataShortcutAsync(JsonObject? parameters)
  {
    var shortcutName = PluginRuntime.GetRequiredString(parameters, "shortcutName");
    var shortcutType = PluginRuntime.GetRequiredString(parameters, "shortcutType");
    var newName = PluginRuntime.GetOptionalString(parameters, "newName");

    if (shortcutType.Equals("corridor", StringComparison.OrdinalIgnoreCase))
    {
      return Task.FromResult<object?>(new Dictionary<string, object?>
      {
        ["shortcutName"] = shortcutName,
        ["shortcutType"] = shortcutType,
        ["newName"] = newName,
        ["status"] = "unsupported",
        ["notes"] = new List<string>
        {
          "Corridor references cannot be promoted in Civil 3D.",
        },
      });
    }

    return Task.FromResult<object?>(new Dictionary<string, object?>
    {
      ["shortcutName"] = shortcutName,
      ["shortcutType"] = shortcutType,
      ["newName"] = newName,
      ["status"] = "manual_step_required",
      ["dialogRequired"] = true,
      ["notes"] = new List<string>
      {
        "Promotion currently requires selecting the reference in Toolspace and using Promote.",
        "The native plugin reports the request and current limits rather than pretending promotion was completed automatically.",
      },
    });
  }

  private static void RegisterShortcutCandidate(AcDbObject dbObject, string objectType, List<Dictionary<string, object?>> incoming, List<Dictionary<string, object?>> exportable)
  {
    var isReference = GetAnyBool(dbObject, "IsReferenceObject", "IsReference", "IsDrefObject") ?? false;
    var name = CivilObjectUtils.GetName(dbObject) ?? CivilObjectUtils.GetHandle(dbObject);

    if (isReference && IsIncomingSupportedType(objectType))
    {
      var sourceFilePath = GetAnyString(dbObject, "SourceFilePath", "ReferencePath", "SourceDrawingPath", "SourceDrawing", "ShortcutSourceFile") ?? string.Empty;
      var isValid = GetAnyBool(dbObject, "IsReferenceValid", "ReferenceIsValid", "IsValid") ?? true;
      var isStale = GetAnyBool(dbObject, "IsReferenceStale", "ReferenceIsStale", "IsOutOfDate", "IsReferenceOutOfDate") ?? false;

      incoming.Add(new Dictionary<string, object?>
      {
        ["objectName"] = name,
        ["objectType"] = objectType,
        ["sourceFilePath"] = sourceFilePath,
        ["isSynced"] = !isStale,
        ["isValid"] = isValid,
      });
      return;
    }

    var isExported = GetAnyBool(dbObject, "IsExportedToDataShortcuts", "IsPublishedAsDataShortcut", "IsSharedAsShortcut") ?? false;
    exportable.Add(new Dictionary<string, object?>
    {
      ["objectName"] = name,
      ["objectType"] = objectType,
      ["isExported"] = isExported,
    });
  }

  private static bool IsIncomingSupportedType(string objectType)
  {
    return objectType is "surface" or "alignment" or "profile" or "pipe_network";
  }

  private static IEnumerable<ObjectId> GetPipeNetworkIds(CivilDocument civilDoc)
  {
    foreach (ObjectId objectId in civilDoc.GetPipeNetworkIds())
    {
      if (objectId != ObjectId.Null)
      {
        yield return objectId;
      }
    }
  }

  private static IEnumerable<ObjectId> GetPressureNetworkIds(CivilDocument civilDoc)
  {
    foreach (ObjectId objectId in civilDoc.GetPressurePipeNetworkIds())
    {
      if (objectId != ObjectId.Null)
      {
        yield return objectId;
      }
    }
  }

  private static bool? GetAnyBool(object value, params string[] propertyNames)
  {
    foreach (var propertyName in propertyNames)
    {
      var propertyValue = CivilObjectUtils.GetBoolProperty(value, propertyName);
      if (propertyValue.HasValue)
      {
        return propertyValue.Value;
      }
    }

    return null;
  }

  private static string? GetAnyString(object value, params string[] propertyNames)
  {
    foreach (var propertyName in propertyNames)
    {
      var propertyValue = CivilObjectUtils.GetStringProperty(value, propertyName);
      if (!string.IsNullOrWhiteSpace(propertyValue))
      {
        return propertyValue;
      }
    }

    return null;
  }

  private static List<string> ParseStringArray(JsonObject? parameters, string name)
  {
    if (PluginRuntime.GetParameter(parameters, name) is not JsonArray array)
    {
      return new List<string>();
    }

    return array
      .Select(item => item?.GetValue<string>())
      .Where(value => !string.IsNullOrWhiteSpace(value))
      .Cast<string>()
      .ToList();
  }

  private static async Task<Dictionary<string, object?>> RequireDictionary(Task<object?> task, string context)
  {
    var value = await task;
    if (value is Dictionary<string, object?> dictionary)
    {
      return dictionary;
    }

    throw new JsonRpcDispatchException("CIVIL3D.TRANSACTION_FAILED", $"Expected '{context}' to return an object result.");
  }
}
