using System.Text.Json.Nodes;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil.DatabaseServices;

namespace Civil3DMcpPlugin;

public static class ProfileCommands
{
  public static Task<object?> ListProfilesAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var profiles = alignment.GetProfileIds()
        .Cast<ObjectId>()
        .Select(id => CivilObjectUtils.GetRequiredObject<Profile>(transaction, id, OpenMode.ForRead))
        .Select(profile => ToProfileSummary(profile, transaction))
        .ToList();

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["profiles"] = profiles,
      };
    });
  }

  public static Task<object?> GetProfileAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var profile = CivilObjectUtils.FindProfileByName(alignment, transaction, profileName, OpenMode.ForRead);
      var entities = ReadProfileEntities(profile);

      return new Dictionary<string, object?>
      {
        ["name"] = profile.Name,
        ["handle"] = CivilObjectUtils.GetHandle(profile),
        ["type"] = AlignmentProfileHelpers.MapProfileType(profile.ProfileType),
        ["style"] = CivilObjectUtils.GetName(transaction.GetObject(profile.StyleId, OpenMode.ForRead)) ?? string.Empty,
        ["layer"] = profile.Layer,
        ["startStation"] = profile.StartingStation,
        ["endStation"] = profile.EndingStation,
        ["minElevation"] = GetElevationExtents(profile).Min,
        ["maxElevation"] = GetElevationExtents(profile).Max,
        ["entityCount"] = entities.Count,
        ["entities"] = entities,
        ["pviCount"] = CountPvis(profile),
        ["pvis"] = AlignmentProfileHelpers.DescribePvis(profile),
        ["gradeUnits"] = "fraction",
        ["units"] = new Dictionary<string, object?>
        {
          ["horizontal"] = CivilObjectUtils.LinearUnits(database),
          ["vertical"] = CivilObjectUtils.LinearUnits(database),
        },
      };
    });
  }

  public static Task<object?> GetProfileElevationAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");
    var station = PluginRuntime.GetRequiredDouble(parameters, "station");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var profile = CivilObjectUtils.FindProfileByName(alignment, transaction, profileName, OpenMode.ForRead);
      AlignmentProfileHelpers.EnsureStationInRange(station, profile.StartingStation, profile.EndingStation, $"profile '{profile.Name}'");
      var elevation = ReadProfileElevation(profile, station);
      var grade = ReadProfileGrade(profile, station);

      return new Dictionary<string, object?>
      {
        ["station"] = station,
        ["elevation"] = elevation,
        ["grade"] = grade,
        ["gradeUnits"] = "fraction",
        ["units"] = CivilObjectUtils.LinearUnits(database),
      };
    });
  }

  public static Task<object?> SampleProfileElevationsAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");
    var interval = PluginRuntime.GetRequiredDouble(parameters, "interval");
    var startStation = PluginRuntime.GetOptionalDouble(parameters, "startStation");
    var endStation = PluginRuntime.GetOptionalDouble(parameters, "endStation");
    if (!(interval > 0) || !double.IsFinite(interval))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"interval must be greater than 0 (got {interval}).");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var profile = CivilObjectUtils.FindProfileByName(alignment, transaction, profileName, OpenMode.ForRead);
      var from = Math.Max(startStation ?? profile.StartingStation, profile.StartingStation);
      var to = Math.Min(endStation ?? profile.EndingStation, profile.EndingStation);
      if (to < from)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Empty station range {from:0.###}-{to:0.###}; profile '{profile.Name}' covers {profile.StartingStation:0.###}-{profile.EndingStation:0.###}.");

      var steps = (long)Math.Floor((to - from) / interval + 1e-9);
      var addEnd = (from + steps * interval) < to - 1e-6;
      var count = steps + 1 + (addEnd ? 1 : 0);
      if (count > MaxProfileSamples)
      {
        var minInterval = Math.Ceiling((to - from) / (MaxProfileSamples - 1) * 100) / 100;
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"Sampling {from:0.###}-{to:0.###} every {interval} needs {count} samples (max {MaxProfileSamples}). Use interval >= {minInterval} or a shorter range.");
      }

      var samples = new List<Dictionary<string, object?>>();
      for (long i = 0; i <= steps; i++)
        samples.Add(Sample(profile, from + i * interval));
      if (addEnd)
        samples.Add(Sample(profile, to));

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["profileName"] = profile.Name,
        ["startStation"] = from,
        ["endStation"] = to,
        ["interval"] = interval,
        ["samples"] = samples,
        ["gradeUnits"] = "fraction",
        ["units"] = CivilObjectUtils.LinearUnits(database),
      };
    });
  }

  private const int MaxProfileSamples = 2000;

  private static Dictionary<string, object?> Sample(Profile profile, double station) => new()
  {
    ["station"] = station,
    ["elevation"] = ReadProfileElevation(profile, station),
    ["grade"] = ReadProfileGrade(profile, station),
  };

  public static Task<object?> CreateProfileFromSurfaceAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");
    var surfaceName = PluginRuntime.GetRequiredString(parameters, "surfaceName");
    var offset = PluginRuntime.GetOptionalDouble(parameters, "offset") ?? 0;

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var surface = CivilObjectUtils.FindSurfaceByName(civilDoc, transaction, surfaceName, OpenMode.ForRead);
      var layerId = LookupUtils.GetLayerId(database, transaction, PluginRuntime.GetOptionalString(parameters, "layer"));
      var styleId = LookupUtils.GetProfileStyleId(civilDoc, transaction, PluginRuntime.GetOptionalString(parameters, "style"));
      var labelSetId = LookupUtils.GetProfileLabelSetId(civilDoc, transaction, PluginRuntime.GetOptionalString(parameters, "labelSet"));
      var profileId = Math.Abs(offset) > 1e-9
        ? Profile.CreateFromSurface(profileName, alignment.ObjectId, surface.ObjectId, layerId, styleId, labelSetId,
            offset, alignment.StartingStation, alignment.EndingStation)
        : Profile.CreateFromSurface(profileName, alignment.ObjectId, surface.ObjectId, layerId, styleId, labelSetId);
      var profile = CivilObjectUtils.GetRequiredObject<Profile>(transaction, profileId, OpenMode.ForRead);

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["profileName"] = profile.Name,
        ["handle"] = CivilObjectUtils.GetHandle(profile),
        ["offset"] = offset,
        ["created"] = true,
      };
    });
  }

  public static Task<object?> CreateLayoutProfileAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");
    var pvis = ReadPvis(PluginRuntime.GetParameter(parameters, "pvis") as JsonArray);
    AlignmentProfileHelpers.EnsureCurvesFit(
      pvis.Select(p => new AlignmentProfileHelpers.PviLayout(p.Station, p.Elevation, p.CurveLength, p.K)).ToList(),
      profileName);

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var layerId = LookupUtils.GetLayerId(database, transaction, PluginRuntime.GetOptionalString(parameters, "layer"));
      var styleId = LookupUtils.GetProfileStyleId(civilDoc, transaction, PluginRuntime.GetOptionalString(parameters, "style"));
      var labelSetId = LookupUtils.GetProfileLabelSetId(civilDoc, transaction, PluginRuntime.GetOptionalString(parameters, "labelSet"));
      var profileId = Profile.CreateByLayout(profileName, alignment.ObjectId, layerId, styleId, labelSetId);
      var profile = CivilObjectUtils.GetRequiredObject<Profile>(transaction, profileId, OpenMode.ForWrite);

      foreach (var pvi in pvis)
      {
        AlignmentProfileHelpers.EnsureStationOnAlignment(pvi.Station, alignment);
        profile.PVIs.AddPVI(pvi.Station, pvi.Elevation);
      }

      // Curves go in after every PVI exists: a PVI only has both tangents once its neighbours are in.
      foreach (var pvi in pvis.Where(p => p.CurveLength.HasValue || p.K.HasValue))
      {
        var target = AlignmentProfileHelpers.RequirePviAt(profile, pvi.Station, AlignmentProfileHelpers.DefaultPviTolerance);
        try
        {
          if (pvi.CurveLength.HasValue)
            profile.Entities.AddFreeSymmetricParabolaByPVIAndCurveLength(target, pvi.CurveLength.Value);
          else
            profile.Entities.AddFreeSymmetricParabolaByPVIAndK(target, pvi.K!.Value);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception exception)
        {
          throw new JsonRpcDispatchException(
            "CIVIL3D.INVALID_INPUT",
            $"Could not add the vertical curve at PVI {pvi.Station}: {exception.Message}. Check that it fits between the neighbouring PVIs and curves. The transaction was not committed.");
        }
      }

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["profileName"] = profile.Name,
        ["pviCount"] = profile.PVIs.Count,
        ["pvis"] = AlignmentProfileHelpers.DescribePvis(profile),
        ["created"] = true,
      };
    });
  }

  private sealed record PviInput(double Station, double Elevation, double? CurveLength, double? K);

  // Validated before the transaction opens so a bad list never leaves a half-built profile.
  private static List<PviInput> ReadPvis(JsonArray? node)
  {
    var result = new List<PviInput>();
    if (node == null)
      return result;

    foreach (var item in node)
    {
      if (item is not JsonObject pvi)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "Each PVI must be an object with station and elevation.");
      var input = new PviInput(
        PluginRuntime.GetRequiredDouble(pvi, "station"),
        PluginRuntime.GetRequiredDouble(pvi, "elevation"),
        PluginRuntime.GetOptionalDouble(pvi, "curveLength"),
        PluginRuntime.GetOptionalDouble(pvi, "k"));
      if (input.CurveLength.HasValue && input.K.HasValue)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"PVI {input.Station}: pass curveLength or k, not both.");
      if (input.CurveLength is <= 0 || input.K is <= 0)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"PVI {input.Station}: curveLength and k must be greater than 0.");
      result.Add(input);
    }

    for (var i = 1; i < result.Count; i++)
    {
      if (result[i].Station <= result[i - 1].Station + 1e-6)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"PVI stations must be strictly increasing ({result[i - 1].Station} then {result[i].Station}).");
    }

    return result;
  }

  public static Task<object?> DeleteProfileAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var profileName = PluginRuntime.GetRequiredString(parameters, "profileName");
    var force = PluginRuntime.GetOptionalBool(parameters, "force") ?? false;

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var profile = CivilObjectUtils.FindProfileByName(alignment, transaction, profileName, OpenMode.ForWrite);
      var corridors = AlignmentProfileHelpers.CorridorsUsing(civilDoc, transaction, alignment.ObjectId, profile.ObjectId);
      if (corridors.Count > 0 && !force)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"Profile '{profile.Name}' is the baseline profile of corridor(s) {string.Join(", ", corridors)}; deleting it breaks them. Pass force: true to delete anyway.");
      }
      profile.Erase();

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["profileName"] = profileName,
        ["deleted"] = true,
      };
    });
  }

  private static Dictionary<string, object?> ToProfileSummary(Profile profile, Transaction transaction)
  {
    var extents = GetElevationExtents(profile);
    return new Dictionary<string, object?>
    {
      ["name"] = profile.Name,
      ["handle"] = CivilObjectUtils.GetHandle(profile),
      ["type"] = AlignmentProfileHelpers.MapProfileType(profile.ProfileType),
      ["style"] = CivilObjectUtils.GetName(transaction.GetObject(profile.StyleId, OpenMode.ForRead)) ?? string.Empty,
      ["startStation"] = profile.StartingStation,
      ["endStation"] = profile.EndingStation,
      ["minElevation"] = extents.Min,
      ["maxElevation"] = extents.Max,
    };
  }

  private static List<Dictionary<string, object?>> ReadProfileEntities(Profile profile)
  {
    var entities = new List<Dictionary<string, object?>>();
    var index = 0;
    foreach (ProfileEntity entity in profile.Entities)
    {
      entities.Add(new Dictionary<string, object?>
      {
        ["index"] = index++,
        ["type"] = AlignmentProfileHelpers.MapProfileEntityType(entity.EntityType),
        ["startStation"] = entity.StartStation,
        ["endStation"] = entity.EndStation,
        ["startElevation"] = entity.StartElevation,
        ["endElevation"] = entity.EndElevation,
        ["grade"] = entity is ProfileTangent tangent ? tangent.Grade : null,
        ["length"] = entity.Length,
      });
    }

    return entities;
  }

  private static (double Min, double Max) GetElevationExtents(Profile profile)
  {
    // Civil 3D calculates profile-wide extents, including interior vertical
    // curve extrema and the numeric fallback required for empty layouts.
    return (profile.ElevationMin, profile.ElevationMax);
  }

  private static int CountPvis(Profile profile)
  {
    return profile.PVIs.Count;
  }

  private static double ReadProfileElevation(Profile profile, double station)
  {
    try
    {
      return profile.ElevationAt(station);
    }
    catch (Exception exception)
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.API_ERROR",
        $"Could not read elevation on profile '{profile.Name}' at station {station}: {exception.Message}");
    }
  }

  private static double ReadProfileGrade(Profile profile, double station)
  {
    try
    {
      return profile.GradeAt(station);
    }
    catch (Exception exception)
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.API_ERROR",
        $"Could not read grade on profile '{profile.Name}' at station {station}: {exception.Message}");
    }
  }
}
