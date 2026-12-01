using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;

namespace Civil3DMcpPlugin;

public static class AlignmentProfileHelpers
{
  public const double DefaultPviTolerance = 0.01;

  public static List<string> CorridorsUsing(CivilDocument civilDoc, Transaction transaction, ObjectId alignmentId, ObjectId? profileId)
  {
    var names = new List<string>();
    foreach (ObjectId corridorId in civilDoc.CorridorCollection)
    {
      if (transaction.GetObject(corridorId, OpenMode.ForRead) is not Corridor corridor)
        continue;
      foreach (Baseline baseline in corridor.Baselines)
      {
        var matches = profileId.HasValue
          ? baseline.ProfileId == profileId.Value
          : baseline.AlignmentId == alignmentId;
        if (matches)
        {
          names.Add(corridor.Name);
          break;
        }
      }
    }
    return names;
  }

  public static ObjectId ResolveHandle(Database database, string handleText)
  {
    if (long.TryParse(handleText.Trim(), System.Globalization.NumberStyles.HexNumber, null, out var value)
      && database.TryGetObjectId(new Handle(value), out var id) && !id.IsErased)
      return id;
    throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"No object with handle '{handleText}' in the drawing.");
  }

  public static void EnsureStationInRange(double station, double start, double end, string what)
  {
    if (station < start - 1e-6 || station > end + 1e-6)
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"Station {N(station)} is outside {what} ({N(start)}-{N(end)}).");
    }
  }

  // The API takes raw stations (no station equations applied); EndingStation is nominal, so with an
  // equation that jumps it rejects valid raw stations or accepts invalid ones.
  public static void EnsureStationOnAlignment(double rawStation, Alignment alignment)
  {
    var start = alignment.StartingStation;
    var end = alignment.StartingStation + alignment.Length;
    if (rawStation >= start - 1e-6 && rawStation <= end + 1e-6)
      return;
    var equations = alignment.StationEquations.Count > 0
      ? " Stations are raw (station equations not applied)."
      : string.Empty;
    throw new JsonRpcDispatchException(
      "CIVIL3D.INVALID_INPUT",
      $"Station {N(rawStation)} is outside alignment '{alignment.Name}' ({N(start)}-{N(end)}).{equations}");
  }

  private static string N(double value) => ResponseShapes.FormatNumber(value);

  public sealed record PviLayout(double Station, double Elevation, double? CurveLength, double? K);

  // Curve lengths given by K come from the grades: L = K · |Δg| (in %). Two adjacent curves must not
  // overlap (half + half <= PVI spacing); Civil 3D does not always reject that on its own.
  public static void EnsureCurvesFit(IReadOnlyList<PviLayout> pvis, string profileName)
  {
    var halves = new double[pvis.Count];
    for (var i = 0; i < pvis.Count; i++)
    {
      var p = pvis[i];
      if (!p.CurveLength.HasValue && !p.K.HasValue)
        continue;
      if (i == 0 || i == pvis.Count - 1)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"PVI {N(p.Station)} is the first or last PVI of '{profileName}'; a vertical curve needs a tangent on each side.");
      var length = p.CurveLength ?? p.K!.Value * Math.Abs(Grade(pvis[i], pvis[i + 1]) - Grade(pvis[i - 1], pvis[i])) * 100.0;
      halves[i] = length / 2;
    }

    for (var i = 0; i + 1 < pvis.Count; i++)
    {
      var spacing = pvis[i + 1].Station - pvis[i].Station;
      if (halves[i] + halves[i + 1] > spacing + 1e-6)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.INVALID_INPUT",
          $"Vertical curves overlap in '{profileName}': PVIs {N(pvis[i].Station)} and {N(pvis[i + 1].Station)} are {N(spacing)} apart but their half-lengths add {N(halves[i] + halves[i + 1])}. Shorten a curve (or lower K) or move the PVIs.");
      }
    }
  }

  private static double Grade(PviLayout from, PviLayout to) =>
    (to.Elevation - from.Elevation) / (to.Station - from.Station);

  public static List<PviLayout> CurrentLayout(Profile profile) =>
    profile.PVIs.Cast<ProfilePVI>()
      .Select(pvi => new PviLayout(
        pvi.RawStation,
        pvi.Elevation,
        IsVerticalCurve(pvi.VerticalCurve) ? pvi.VerticalCurve!.Length : null,
        null))
      .ToList();

  public static string MapProfileType(ProfileType type) => type switch
  {
    ProfileType.EG => "surface",
    ProfileType.FG => "layout",
    ProfileType.Superimposed => "superimposed",
    ProfileType.CorridorFeature => "corridor_feature",
    ProfileType.File => "file",
    ProfileType.OffsetProfile => "offset",
    ProfileType.CurbReturnProfile => "curb_return",
    _ => type.ToString(),
  };

  public static string MapProfileEntityType(ProfileEntityType type) => type switch
  {
    ProfileEntityType.Tangent => "tangent",
    ProfileEntityType.Circular => "circular_curve",
    ProfileEntityType.ParabolaSymmetric => "parabola",
    ProfileEntityType.ParabolaAsymmetric => "asymmetric_parabola",
    _ => "tangent",
  };

  public static bool IsVerticalCurve(ProfileEntity? entity) =>
    entity is ProfileParabolaSymmetric or ProfileParabolaAsymmetric or ProfileCircular;

  public static (double GradeIn, double GradeOut, bool IsSag)? CurveGrades(ProfileEntity entity) => entity switch
  {
    ProfileParabolaSymmetric p => (p.GradeIn, p.GradeOut, p.CurveType == VerticalCurveType.Sag),
    ProfileParabolaAsymmetric p => (p.GradeIn, p.GradeOut, p.CurveType == VerticalCurveType.Sag),
    ProfileCircular c => (c.GradeIn, c.GradeOut, c.CurveType == VerticalCurveType.Sag),
    _ => null,
  };

  // API grades are fractions; K is defined as L / A with A in percent.
  public static double? KFromCurve(double length, double gradeIn, double gradeOut)
  {
    var aPercent = Math.Abs(gradeOut - gradeIn) * 100.0;
    return aPercent > 1e-9 ? length / aPercent : null;
  }

  public static List<Dictionary<string, object?>> DescribePvis(Profile profile)
  {
    var result = new List<Dictionary<string, object?>>();
    var index = 0;
    foreach (ProfilePVI pvi in profile.PVIs)
    {
      var curve = pvi.VerticalCurve;
      double? length = null;
      double? k = null;
      string? curveKind = null;
      if (IsVerticalCurve(curve))
      {
        length = curve!.Length;
        k = KFromCurve(curve.Length, pvi.GradeIn, pvi.GradeOut);
        curveKind = CurveGrades(curve)?.IsSag == true ? "sag" : "crest";
      }
      result.Add(new Dictionary<string, object?>
      {
        ["index"] = index++,
        ["station"] = Math.Round(pvi.RawStation, 4),
        ["elevation"] = Math.Round(pvi.Elevation, 4),
        ["gradeInPercent"] = SafePercent(() => pvi.GradeIn),
        ["gradeOutPercent"] = SafePercent(() => pvi.GradeOut),
        ["curveLength"] = length.HasValue ? Math.Round(length.Value, 3) : null,
        ["k"] = k.HasValue ? Math.Round(k.Value, 2) : null,
        ["curveType"] = curveKind,
      });
    }
    return result;
  }

  // The first/last PVI has no incoming/outgoing grade and the API throws instead of returning 0.
  private static double? SafePercent(Func<double> read)
  {
    try
    {
      var value = read();
      return double.IsFinite(value) ? Math.Round(value * 100.0, 4) : null;
    }
    catch (Exception)
    {
      return null;
    }
  }

  public static (ProfilePVI? Pvi, int Index, double Distance) NearestPvi(Profile profile, double station)
  {
    ProfilePVI? best = null;
    var bestIndex = -1;
    var bestDistance = double.MaxValue;
    var index = 0;
    foreach (ProfilePVI pvi in profile.PVIs)
    {
      var distance = Math.Abs(pvi.RawStation - station);
      if (distance < bestDistance)
      {
        best = pvi;
        bestIndex = index;
        bestDistance = distance;
      }
      index++;
    }
    return (best, bestIndex, bestDistance);
  }

  public static ProfilePVI RequirePviAt(Profile profile, double station, double tolerance)
  {
    var (pvi, _, distance) = NearestPvi(profile, station);
    if (pvi == null || distance > tolerance)
    {
      var stations = profile.PVIs.Cast<ProfilePVI>().Select(p => p.RawStation);
      throw new JsonRpcDispatchException(
        "CIVIL3D.OBJECT_NOT_FOUND",
        $"No PVI within {N(tolerance)} of station {N(station)} in profile '{profile.Name}'. PVIs: {ResponseShapes.FormatNearestStation(stations, station)} Pass the exact station or a larger tolerance.");
    }
    return pvi;
  }

  public static void EnsureLayoutProfile(Profile profile)
  {
    if (profile.ProfileType != ProfileType.FG)
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.INVALID_INPUT",
        $"Profile '{profile.Name}' is a {MapProfileType(profile.ProfileType)} profile; PVIs can only be edited on layout profiles.");
    }
  }
}
