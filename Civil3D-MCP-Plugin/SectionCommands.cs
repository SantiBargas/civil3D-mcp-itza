using System.Text.Json.Nodes;
using System.IO;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using System.Linq;
using System.Globalization;
using System.Text;
using CivilSurface = Autodesk.Civil.DatabaseServices.Surface;

namespace Civil3DMcpPlugin;

public static class SectionCommands
{
  private const double DefaultStationTolerance = 0.01;
  private const int MaxSectionsPerPage = 100;
  private const int MaxSummaryStations = 200;

  public static Task<object?> ListSampleLineGroupsAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var sampleLineGroups = new List<Dictionary<string, object?>>();
      foreach (var group in ListSampleLineGroups(alignment, transaction))
      {
        var stations = new List<double>();
        foreach (ObjectId sampleLineId in group.GetSampleLineIds())
        {
          var sampleLine = CivilObjectUtils.GetRequiredObject<SampleLine>(transaction, sampleLineId, OpenMode.ForRead);
          stations.Add(Math.Round(sampleLine.Station, 4));
        }

        sampleLineGroups.Add(new Dictionary<string, object?>
        {
          ["name"] = group.Name,
          ["handle"] = CivilObjectUtils.GetHandle(group),
          ["sampleLineCount"] = stations.Count,
          ["stations"] = stations,
        });
      }

      return new Dictionary<string, object?>
      {
        ["sampleLineGroups"] = sampleLineGroups,
      };
    });
  }

  public static Task<object?> CreateSampleLinesAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var groupName = PluginRuntime.GetRequiredString(parameters, "groupName");
    var leftWidth = PluginRuntime.GetRequiredDouble(parameters, "leftWidth");
    var rightWidth = PluginRuntime.GetRequiredDouble(parameters, "rightWidth");
    var interval = PluginRuntime.GetOptionalDouble(parameters, "interval");
    var requestedStations = ReadDoubleArray(parameters, "stations");
    var requestedSurfaces = ReadStringSet(parameters, "surfaces");

    if (leftWidth <= 0 || rightWidth <= 0)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "leftWidth and rightWidth must be greater than 0.");
    if (requestedStations.Count == 0 && !(interval > 0))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "createSampleLines requires stations or an interval greater than 0.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      if (ListSampleLineGroups(alignment, transaction).Any(g => string.Equals(g.Name, groupName, StringComparison.OrdinalIgnoreCase)))
        throw new JsonRpcDispatchException("CIVIL3D.CONFLICT", $"Sample line group '{groupName}' already exists on alignment '{alignment.Name}'. Delete it first (sample_line_group_delete) or use another groupName.");

      var start = alignment.StartingStation;
      var end = alignment.EndingStation;
      var stations = new List<double>();
      if (requestedStations.Count > 0)
      {
        var outOfRange = requestedStations.Where(s => s < start - 1e-6 || s > end + 1e-6).ToList();
        if (outOfRange.Count > 0)
          throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Station(s) {string.Join(", ", outOfRange.Select(FormatStation))} outside alignment '{alignment.Name}' range {FormatStation(start)} - {FormatStation(end)}.");
        stations.AddRange(requestedStations);
      }
      else
      {
        for (var i = 0; start + i * interval!.Value < end - 0.0001; i++)
          stations.Add(start + i * interval.Value);
        stations.Add(end);
      }

      // Stations closer than 1 mm would produce duplicate sample line names.
      // Rounding can push the last station past the alignment end (183.308738 -> 183.309): PointLocation then throws PointNotOnEntity.
      var ordered = stations.Select(s => Math.Clamp(Math.Round(s, 3), start, end)).Distinct().OrderBy(s => s).ToList();

      var groupId = SampleLineGroup.Create(groupName, alignment.ObjectId);
      var group = CivilObjectUtils.GetRequiredObject<SampleLineGroup>(transaction, groupId, OpenMode.ForWrite);
      var available = new List<string>();
      var sampled = new List<string>();
      foreach (SectionSource source in group.GetSectionSources())
      {
        var sourceName = source.SourceName;
        available.Add(sourceName);
        source.IsSampled = requestedSurfaces.Count == 0 || requestedSurfaces.Contains(sourceName);
        if (source.IsSampled) sampled.Add(sourceName);
      }
      var missing = requestedSurfaces.Where(name => !available.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList();
      if (missing.Count > 0)
        throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Section source(s) {string.Join(", ", missing)} not found. {ResponseShapes.FormatAvailable(available)}");

      var lineHandles = new List<string>();
      foreach (var station in ordered)
      {
        double x1 = 0, y1 = 0, x2 = 0, y2 = 0;
        alignment.PointLocation(station, -leftWidth, ref x1, ref y1);
        alignment.PointLocation(station, rightWidth, ref x2, ref y2);
        var points = new Point2dCollection
        {
          new(x1, y1),
          new(x2, y2),
        };
        var lineId = SampleLine.Create($"{groupName} {station.ToString("0.###", CultureInfo.InvariantCulture)}", groupId, points);
        lineHandles.Add(lineId.Handle.ToString());
      }

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["sampleLineGroupName"] = group.Name,
        ["sampleLineGroupHandle"] = CivilObjectUtils.GetHandle(group),
        ["sampleLineHandles"] = lineHandles,
        ["created"] = ordered.Count,
        ["stations"] = ordered,
        ["sampledSources"] = sampled,
      };
    });
  }

  public static Task<object?> GetSectionDataAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var sampleLineGroupName = PluginRuntime.GetRequiredString(parameters, "sampleLineGroupName");
    var station = PluginRuntime.GetOptionalDouble(parameters, "station");
    var stations = ReadDoubleArray(parameters, "stations");
    var tolerance = PluginRuntime.GetOptionalDouble(parameters, "tolerance") ?? DefaultStationTolerance;
    var requestedSurfaces = ReadStringSet(parameters, "surfaces");
    var maxSections = PluginRuntime.GetOptionalInt(parameters, "maxSections");
    var startIndex = PluginRuntime.GetOptionalInt(parameters, "startIndex") ?? 0;
    if (maxSections is <= 0 or > MaxSectionsPerPage)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"maxSections must be between 1 and {MaxSectionsPerPage}.");
    }
    if (startIndex < 0)
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "startIndex must be >= 0.");
    }
    if (station.HasValue) stations.Insert(0, station.Value);
    var singleStation = station.HasValue && stations.Count == 1;

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var group = FindSampleLineGroup(alignment, transaction, sampleLineGroupName);
      var sampleLines = group.GetSampleLineIds()
        .Cast<ObjectId>()
        .Select(id => CivilObjectUtils.GetRequiredObject<SampleLine>(transaction, id, OpenMode.ForRead))
        .OrderBy(line => line.Station)
        .ToList();

      var units = new Dictionary<string, object?>
      {
        ["horizontal"] = CivilObjectUtils.LinearUnits(database),
        ["vertical"] = CivilObjectUtils.LinearUnits(database),
      };

      var sourceNames = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (var line in sampleLines)
      {
        foreach (ObjectId sectionId in line.GetSectionIds())
        {
          if (transaction.GetObject(sectionId, OpenMode.ForRead) is Autodesk.Civil.DatabaseServices.Section section)
          {
            sourceNames.Add(section.SourceName);
          }
        }
      }
      var unknownSurfaces = requestedSurfaces.Where(name => !sourceNames.Contains(name)).ToList();
      if (unknownSurfaces.Count > 0)
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.OBJECT_NOT_FOUND",
          $"Section source(s) {string.Join(", ", unknownSurfaces.Select(name => $"'{name}'"))} not found in group '{group.Name}'. {ResponseShapes.FormatAvailable(sourceNames)}");
      }

      // Every station × source × point of a large group can exceed 1 MB: without stations or a page size only the summary goes back.
      if (stations.Count == 0 && !maxSections.HasValue)
      {
        return new Dictionary<string, object?>
        {
          ["sampleLineCount"] = sampleLines.Count,
          ["stations"] = sampleLines.Take(MaxSummaryStations).Select(line => Math.Round(line.Station, 4)).ToList(),
          ["stationsTruncated"] = sampleLines.Count > MaxSummaryStations,
          ["sources"] = sourceNames.ToList(),
          ["units"] = units,
          ["hint"] = "Pass station/stations, or maxSections (+ startIndex) to page through the sections.",
        };
      }

      var selected = stations.Count == 0
        ? sampleLines.Skip(startIndex).Take(maxSections!.Value).ToList()
        : stations.Select(requested => FindNearestSampleLine(sampleLines, requested, tolerance, group.Name)).Distinct().ToList();

      var sections = selected.Select(line => new Dictionary<string, object?>
      {
        ["station"] = Math.Round(line.Station, 4),
        ["sampleLineName"] = line.Name,
        ["surfaces"] = ReadSections(line, alignment, transaction, requestedSurfaces),
      }).ToList();
      if (singleStation)
      {
        return new Dictionary<string, object?>
        {
          ["station"] = sections[0]["station"],
          ["surfaces"] = sections[0]["surfaces"],
          ["units"] = units,
        };
      }
      var result = new Dictionary<string, object?>
      {
        ["sections"] = sections,
        ["count"] = sections.Count,
        ["units"] = units,
      };
      if (stations.Count == 0)
      {
        var next = startIndex + sections.Count;
        result["totalSampleLines"] = sampleLines.Count;
        result["nextStartIndex"] = next < sampleLines.Count ? next : null;
      }
      return result;
    });
  }

  private static SampleLine FindNearestSampleLine(List<SampleLine> sampleLines, double station, double tolerance, string groupName)
  {
    var nearest = sampleLines.OrderBy(line => Math.Abs(line.Station - station)).FirstOrDefault();
    if (nearest == null || Math.Abs(nearest.Station - station) > tolerance)
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.OBJECT_NOT_FOUND",
        $"No sample line within {FormatStation(tolerance)} of station {FormatStation(station)} in group '{groupName}'. {ResponseShapes.FormatNearestStation(sampleLines.Select(l => l.Station), station)}");
    }
    return nearest;
  }

  private static List<Dictionary<string, object?>> ReadSections(SampleLine sampleLine, Alignment alignment, Transaction transaction, HashSet<string> requestedSurfaces)
  {
    var result = new List<Dictionary<string, object?>>();
    foreach (ObjectId sectionId in sampleLine.GetSectionIds())
    {
      // Corridor and pipe sources may produce section objects that are not a plain Section.
      if (transaction.GetObject(sectionId, OpenMode.ForRead) is not Autodesk.Civil.DatabaseServices.Section section) continue;
      var sourceName = section.SourceName;
      if (requestedSurfaces.Count > 0 && !requestedSurfaces.Contains(sourceName)) continue;

      var points = ValidSectionPoints(section, sampleLine, alignment, transaction, out var dropped);
      var entry = new Dictionary<string, object?>
      {
        ["surfaceName"] = sourceName,
        ["sourceType"] = section.SourceType.ToString(),
        ["offsets"] = points.Select(point => Math.Round(point.X, 3)).ToList(),
        ["elevations"] = points.Select(point => Math.Round(point.Y, 3)).ToList(),
      };
      if (dropped > 0)
      {
        entry["pointsOutsideSource"] = dropped;
        if (points.Count == 0) entry["noData"] = true;
      }
      result.Add(entry);
    }
    return result;
  }

  private const double SurfaceEdgeProbe = 0.05;

  // Civil 3D fills the sampled swath with points even where the source surface has no data (0, ~98 or
  // extrapolated values past a Daylight edge): keep only points whose plan location falls on the surface.
  private static List<Point2d> ValidSectionPoints(
    Autodesk.Civil.DatabaseServices.Section section, SampleLine sampleLine, Alignment alignment, Transaction transaction, out int dropped)
  {
    var all = new List<Point2d>();
    foreach (SectionPoint point in section.SectionPoints) all.Add(new Point2d(point.Location.X, point.Location.Y));
    dropped = 0;
    var surface = SectionSourceSurface(section, transaction);
    var toPlan = surface == null ? null : BuildOffsetToPlan(sampleLine, alignment);
    if (surface == null || toPlan == null) return all;

    var valid = new List<Point2d>(all.Count);
    foreach (var point in all)
    {
      if (HasSurfaceDataNear(surface, toPlan(point.X))) valid.Add(point);
      else dropped++;
    }
    return valid;
  }

  private static CivilSurface? SectionSourceSurface(Autodesk.Civil.DatabaseServices.Section section, Transaction transaction)
  {
    // Live 11-25: CorridorSurfaceId throws InvalidOperationException on sections that are not corridor surfaces.
    var ids = new List<ObjectId> { section.SourceId };
    if (section.SourceType == SectionSourceType.CorridorSurface) ids.Add(section.CorridorSurfaceId);
    foreach (var id in ids)
    {
      if (id.IsNull || !id.IsValid || id.IsErased) continue;
      try
      {
        if (transaction.GetObject(id, OpenMode.ForRead) is CivilSurface surface) return surface;
      }
      catch (Autodesk.AutoCAD.Runtime.Exception)
      {
      }
    }
    return null;
  }

  private static bool HasSurfaceDataNear(CivilSurface surface, Point2d location)
  {
    // Points that lie exactly on the outer boundary (e.g. the daylight edge of a corridor surface) can fail the exact lookup.
    var probes = new[] { (0.0, 0.0), (1.0, 0.0), (-1.0, 0.0), (0.0, 1.0), (0.0, -1.0), (0.7071, 0.7071), (-0.7071, 0.7071), (0.7071, -0.7071), (-0.7071, -0.7071) };
    foreach (var (dx, dy) in probes)
    {
      try
      {
        surface.FindElevationAtXY(location.X + dx * SurfaceEdgeProbe, location.Y + dy * SurfaceEdgeProbe);
        return true;
      }
      catch (System.Exception)
      {
      }
    }
    return false;
  }

  private static Func<double, Point2d>? BuildOffsetToPlan(SampleLine sampleLine, Alignment alignment)
  {
    var vertices = new List<Point2d>();
    foreach (SampleLineVertex vertex in sampleLine.Vertices) vertices.Add(new Point2d(vertex.Location.X, vertex.Location.Y));
    if (vertices.Count < 2) return null;

    double cx = 0, cy = 0, lx = 0, ly = 0;
    try
    {
      alignment.PointLocation(sampleLine.Station, 0, ref cx, ref cy);
      alignment.PointLocation(sampleLine.Station, -1, ref lx, ref ly);
    }
    catch (System.Exception)
    {
      return null;
    }
    var center = new Point2d(cx, cy);
    var toLeft = new Vector2d(lx - cx, ly - cy);
    if (toLeft.Length < 1e-9) return null;
    if ((vertices[0] - center).DotProduct(toLeft) < (vertices[^1] - center).DotProduct(toLeft)) vertices.Reverse();

    var cumulative = new double[vertices.Count];
    for (var i = 1; i < vertices.Count; i++) cumulative[i] = cumulative[i - 1] + vertices[i - 1].GetDistanceTo(vertices[i]);

    var centerStation = 0.0;
    var best = double.MaxValue;
    for (var i = 0; i < vertices.Count - 1; i++)
    {
      var segment = vertices[i + 1] - vertices[i];
      var length = segment.Length;
      if (length < 1e-9) continue;
      var t = Math.Clamp((center - vertices[i]).DotProduct(segment) / (length * length), 0, 1);
      var foot = vertices[i] + segment * t;
      var distance = foot.GetDistanceTo(center);
      if (distance < best)
      {
        best = distance;
        centerStation = cumulative[i] + t * length;
      }
    }

    return offset =>
    {
      // Offsets grow from left (negative) to right along the oriented polyline; beyond the ends, extend the end segments.
      var target = centerStation + offset;
      var index = 0;
      while (index < vertices.Count - 2 && target > cumulative[index + 1]) index++;
      var segment = vertices[index + 1] - vertices[index];
      var length = segment.Length;
      return length < 1e-9 ? vertices[index] : vertices[index] + segment * ((target - cumulative[index]) / length);
    };
  }

  // -------------------------------------------------------------------------
  // createSectionViews / createSectionViewGroup (same implementation)
  // -------------------------------------------------------------------------

  public static Task<object?> CreateSectionViewsAsync(JsonObject? parameters) => CreateSectionViewsCoreAsync(parameters);

  public static Task<object?> CreateSectionViewGroupAsync(JsonObject? parameters) => CreateSectionViewsCoreAsync(parameters);

  private static Task<object?> CreateSectionViewsCoreAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var sampleLineGroupName = PluginRuntime.GetRequiredString(parameters, "sampleLineGroupName");
    var insertionX = PluginRuntime.GetRequiredDouble(parameters, "insertionX");
    var insertionY = PluginRuntime.GetRequiredDouble(parameters, "insertionY");
    var style = PluginRuntime.GetOptionalString(parameters, "style");
    var bandSetStyle = PluginRuntime.GetOptionalString(parameters, "bandSetStyle");
    var plotStyle = PluginRuntime.GetOptionalString(parameters, "plotStyle");
    var leftOffset = PluginRuntime.GetOptionalDouble(parameters, "leftOffset");
    var rightOffset = PluginRuntime.GetOptionalDouble(parameters, "rightOffset");
    var stationStart = PluginRuntime.GetOptionalDouble(parameters, "stationStart");
    var stationEnd = PluginRuntime.GetOptionalDouble(parameters, "stationEnd");
    var sheetTemplate = PluginRuntime.GetOptionalString(parameters, "sheetTemplate");
    var layoutName = PluginRuntime.GetOptionalString(parameters, "layoutName");

    if (leftOffset.HasValue != rightOffset.HasValue)
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "leftOffset and rightOffset must be supplied together.");
    if (string.IsNullOrWhiteSpace(sheetTemplate) != string.IsNullOrWhiteSpace(layoutName))
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "sheetTemplate and layoutName must be supplied together.");
    if (!string.IsNullOrWhiteSpace(sheetTemplate) && !File.Exists(sheetTemplate))
      throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Sheet template '{sheetTemplate}' was not found.");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var group = FindSampleLineGroup(alignment, transaction, sampleLineGroupName);
      // Only look styles up when a name was given: without one the drawing defaults apply.
      var styleId = string.IsNullOrWhiteSpace(style) ? ObjectId.Null : LookupUtils.GetSectionViewStyleId(civilDoc, transaction, style);
      var bandSetId = string.IsNullOrWhiteSpace(bandSetStyle) ? ObjectId.Null : LookupUtils.GetSectionViewBandSetId(civilDoc, transaction, bandSetStyle);
      var plotStyleId = string.IsNullOrWhiteSpace(plotStyle) ? ObjectId.Null : LookupUtils.GetGroupPlotStyleId(civilDoc, transaction, plotStyle);
      var insertionPoint = new Point3d(insertionX, insertionY, 0);

      var start = stationStart ?? alignment.StartingStation;
      var end = stationEnd ?? alignment.EndingStation;
      if (start > end + 1e-6 || start < alignment.StartingStation - 1e-6 || end > alignment.EndingStation + 1e-6)
        throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", $"Station range {FormatStation(start)} - {FormatStation(end)} is invalid for alignment '{alignment.Name}' ({FormatStation(alignment.StartingStation)} - {FormatStation(alignment.EndingStation)}).");

      // Offsets arrive as distances; Civil 3D measures them from the alignment, left negative.
      double? left = leftOffset.HasValue ? -Math.Abs(leftOffset.Value) : null;
      double? right = rightOffset.HasValue ? Math.Abs(rightOffset.Value) : null;

      using var rangeOptions = new SectionViewGroupCreationRangeOptions(group.ObjectId);
      if (left.HasValue)
      {
        rangeOptions.UseUserSpecifiedOffset = true;
        rangeOptions.SetOffsetRange(left.Value, right!.Value);
      }
      var placementOptions = new SectionViewGroupCreationPlacementOptions();
      if (string.IsNullOrWhiteSpace(sheetTemplate))
      {
        placementOptions.UseDraftPlacement();
      }
      else
      {
        var layouts = placementOptions.GetAvailableLayoutNames(sheetTemplate) ?? Array.Empty<string>();
        if (!layouts.Contains(layoutName, StringComparer.OrdinalIgnoreCase))
          throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"Layout '{layoutName}' not found in '{sheetTemplate}'. {ResponseShapes.FormatAvailable(layouts)}");
        placementOptions.UseProductionPlacement(sheetTemplate, layoutName);
      }

      var createdGroup = group.SectionViewGroups.Add(insertionPoint, start, end, rangeOptions, placementOptions);
      if (!plotStyleId.IsNull)
        createdGroup.PlotStyleId = plotStyleId;

      var createdViews = OpenSectionViews(createdGroup, transaction, OpenMode.ForWrite).ToList();
      if (left.HasValue)
      {
        foreach (var view in createdViews.Where(v => v.IsOffsetRangeAutomatic))
        {
          view.IsOffsetRangeAutomatic = false;
          view.OffsetLeft = left.Value;
          view.OffsetRight = right!.Value;
        }
      }
      ApplySectionViewStyles(createdViews, styleId, bandSetId);

      var first = createdViews.FirstOrDefault();
      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["sampleLineGroupName"] = group.Name,
        ["sectionViewGroupName"] = createdGroup.Name,
        ["sectionViews"] = createdViews.Select(v => new Dictionary<string, object?> { ["name"] = v.Name, ["handle"] = CivilObjectUtils.GetHandle(v) }).ToList(),
        ["created"] = createdViews.Count,
        ["placement"] = string.IsNullOrWhiteSpace(sheetTemplate) ? "draft" : $"production ({layoutName})",
        ["offsetRange"] = first == null ? null : new Dictionary<string, object?>
        {
          ["automatic"] = first.IsOffsetRangeAutomatic,
          ["left"] = Math.Round(first.OffsetLeft, 3),
          ["right"] = Math.Round(first.OffsetRight, 3),
        },
        ["style"] = first?.StyleName,
        ["insertionPoint"] = new Dictionary<string, object?>
        {
          ["x"] = insertionPoint.X,
          ["y"] = insertionPoint.Y,
        },
      };
    });
  }

  // -------------------------------------------------------------------------
  // listSectionViews
  // -------------------------------------------------------------------------

  public static Task<object?> ListSectionViewsAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetOptionalString(parameters, "alignmentName");
    var sampleLineGroupName = PluginRuntime.GetOptionalString(parameters, "sampleLineGroupName");

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignments = new List<Alignment>();
      if (string.IsNullOrWhiteSpace(alignmentName))
      {
        alignments.AddRange(
          civilDoc.GetAlignmentIds()
            .Cast<ObjectId>()
            .Select(id => CivilObjectUtils.GetRequiredObject<Alignment>(transaction, id, OpenMode.ForRead)));
      }
      else
      {
        alignments.Add(CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName));
      }

      var groups = new List<Dictionary<string, object?>>();
      var count = 0;
      var groupFound = false;
      foreach (var alignment in alignments)
      {
        foreach (var group in ListSampleLineGroups(alignment, transaction, sampleLineGroupName))
        {
          groupFound = true;
          var views = EnumerateSectionViews(group, transaction).Select(view => MapSectionViewSummary(view, transaction)).ToList();
          if (views.Count == 0) continue;
          count += views.Count;
          groups.Add(new Dictionary<string, object?>
          {
            ["alignmentName"] = alignment.Name,
            ["sampleLineGroupName"] = group.Name,
            ["views"] = views,
          });
        }
      }

      if (!groupFound && !string.IsNullOrWhiteSpace(sampleLineGroupName))
      {
        throw new JsonRpcDispatchException(
          "CIVIL3D.OBJECT_NOT_FOUND",
          $"Sample line group '{sampleLineGroupName}' was not found{(string.IsNullOrWhiteSpace(alignmentName) ? "" : $" on alignment '{alignmentName}'")}.");
      }

      return new Dictionary<string, object?>
      {
        ["groups"] = groups,
        ["count"] = count,
      };
    });
  }

  // -------------------------------------------------------------------------
  // updateSectionViewStyles
  // -------------------------------------------------------------------------

  public static Task<object?> UpdateSectionViewStylesAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var sampleLineGroupName = PluginRuntime.GetRequiredString(parameters, "sampleLineGroupName");
    var style = PluginRuntime.GetOptionalString(parameters, "style");
    var bandSetStyle = PluginRuntime.GetOptionalString(parameters, "bandSetStyle");
    var stations = ReadDoubleArray(parameters, "stations");

    if (string.IsNullOrWhiteSpace(style) && string.IsNullOrWhiteSpace(bandSetStyle))
    {
      throw new JsonRpcDispatchException("CIVIL3D.INVALID_INPUT", "updateSectionViewStyles requires 'style' or 'bandSetStyle'.");
    }

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var group = FindSampleLineGroup(alignment, transaction, sampleLineGroupName);
      var styleId = string.IsNullOrWhiteSpace(style) ? ObjectId.Null : LookupUtils.GetSectionViewStyleId(civilDoc, transaction, style);
      var bandSetId = string.IsNullOrWhiteSpace(bandSetStyle) ? ObjectId.Null : LookupUtils.GetSectionViewBandSetId(civilDoc, transaction, bandSetStyle);

      var sectionViews = EnumerateSectionViews(group, transaction).ToList();
      if (sectionViews.Count == 0)
      {
        throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"No section views exist for sample line group '{sampleLineGroupName}'.");
      }

      if (stations.Count > 0)
      {
        var withStation = sectionViews
          .Select(view => (view, station: CivilObjectUtils.GetRequiredObject<SampleLine>(transaction, view.SampleLineId, OpenMode.ForRead).Station))
          .ToList();
        var missing = stations.Where(s => !withStation.Any(v => Math.Abs(v.station - s) <= DefaultStationTolerance)).ToList();
        if (missing.Count > 0)
          throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"No section view at station(s) {string.Join(", ", missing.Select(FormatStation))}. Views: {string.Join(", ", withStation.Select(v => FormatStation(v.station)))}.");
        sectionViews = withStation.Where(v => stations.Any(s => Math.Abs(v.station - s) <= DefaultStationTolerance)).Select(v => v.view).ToList();
      }

      var styleUpdated = ApplySectionViewStyles(sectionViews, styleId, bandSetId);

      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["sampleLineGroupName"] = group.Name,
        ["updated"] = styleUpdated,
      };
    });
  }

  // -------------------------------------------------------------------------
  // deleteSampleLineGroup
  // -------------------------------------------------------------------------

  public static Task<object?> DeleteSampleLineGroupAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var sampleLineGroupName = PluginRuntime.GetRequiredString(parameters, "sampleLineGroupName");

    return CivilExecution.WriteAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var group = FindSampleLineGroup(alignment, transaction, sampleLineGroupName);
      var sampleLineCount = group.GetSampleLineIds().Count;
      var viewCount = EnumerateSectionViews(group, transaction).Count();
      group.UpgradeOpen();
      group.Erase();
      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["sampleLineGroupName"] = sampleLineGroupName,
        ["sampleLineCount"] = sampleLineCount,
        ["sectionViewCount"] = viewCount,
        ["deleted"] = true,
      };
    });
  }

  // -------------------------------------------------------------------------
  // exportSectionData
  // -------------------------------------------------------------------------

  public static Task<object?> ExportSectionDataAsync(JsonObject? parameters)
  {
    var alignmentName = PluginRuntime.GetRequiredString(parameters, "alignmentName");
    var sampleLineGroupName = PluginRuntime.GetRequiredString(parameters, "sampleLineGroupName");
    var outputPath = PluginRuntime.GetRequiredString(parameters, "outputPath");
    var includeElevations = PluginRuntime.GetOptionalBool(parameters, "includeElevations") ?? true;
    var stationStart = PluginRuntime.GetOptionalDouble(parameters, "stationStart");
    var stationEnd = PluginRuntime.GetOptionalDouble(parameters, "stationEnd");
    var overwrite = PluginRuntime.GetOptionalBool(parameters, "overwrite") ?? false;

    return CivilExecution.ReadAsync<object?>((doc, civilDoc, database, transaction) =>
    {
      var alignment = CivilObjectUtils.FindAlignmentByName(civilDoc, transaction, alignmentName);
      var group = FindSampleLineGroup(alignment, transaction, sampleLineGroupName);
      var csv = new StringBuilder("Station,Source,Offset");
      if (includeElevations) csv.Append(",Elevation");
      csv.AppendLine();
      var rowsWritten = 0;
      var pointsOutsideSource = 0;

      foreach (ObjectId sampleLineId in group.GetSampleLineIds())
      {
        var sampleLine = CivilObjectUtils.GetRequiredObject<SampleLine>(transaction, sampleLineId, OpenMode.ForRead);
        if (stationStart.HasValue && sampleLine.Station < stationStart.Value) continue;
        if (stationEnd.HasValue && sampleLine.Station > stationEnd.Value) continue;

        foreach (ObjectId sectionId in sampleLine.GetSectionIds())
        {
          if (transaction.GetObject(sectionId, OpenMode.ForRead) is not Autodesk.Civil.DatabaseServices.Section section) continue;
          var points = ValidSectionPoints(section, sampleLine, alignment, transaction, out var dropped);
          foreach (var point in points)
          {
            csv.Append(sampleLine.Station.ToString("0.####", CultureInfo.InvariantCulture))
              .Append(',').Append(EscapeCsv(section.SourceName))
              .Append(',').Append(point.X.ToString("0.####", CultureInfo.InvariantCulture));
            if (includeElevations)
              csv.Append(',').Append(point.Y.ToString("0.####", CultureInfo.InvariantCulture));
            csv.AppendLine();
            rowsWritten++;
          }
          pointsOutsideSource += dropped;
        }
      }

      var canonicalPath = FileBoundary.WriteAllTextAtomic(
        outputPath, csv.ToString(), Encoding.UTF8, overwrite, ".csv");
      return new Dictionary<string, object?>
      {
        ["alignmentName"] = alignment.Name,
        ["sampleLineGroupName"] = group.Name,
        ["outputPath"] = canonicalPath,
        ["rowsWritten"] = rowsWritten,
        ["pointsOutsideSource"] = pointsOutsideSource,
        ["includeElevations"] = includeElevations,
        ["units"] = CivilObjectUtils.LinearUnits(database),
      };
    });
  }

  private static string EscapeCsv(string value)
  {
    if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
      return $"\"{value.Replace("\"", "\"\"")}\"";
    return value;
  }

  internal static string FormatStation(double station) => station.ToString("0.###", CultureInfo.InvariantCulture);

  internal static List<double> ReadDoubleArray(JsonObject? parameters, string name)
  {
    return (PluginRuntime.GetParameter(parameters, name) as JsonArray)?
      .Where(node => node != null)
      .Select(node => node!.GetValue<double>())
      .ToList() ?? new List<double>();
  }

  private static HashSet<string> ReadStringSet(JsonObject? parameters, string name)
  {
    return (PluginRuntime.GetParameter(parameters, name) as JsonArray)?
      .Select(node => node?.GetValue<string>())
      .Where(value => !string.IsNullOrWhiteSpace(value))
      .Cast<string>()
      .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  }

  internal static SampleLineGroup FindSampleLineGroup(Alignment alignment, Transaction transaction, string sampleLineGroupName)
  {
    var groups = ListSampleLineGroups(alignment, transaction).ToList();
    if (groups.Count == 0)
    {
      throw new JsonRpcDispatchException("CIVIL3D.OBJECT_NOT_FOUND", $"No sample line groups exist for alignment '{alignment.Name}'.");
    }

    var match = groups.FirstOrDefault(group => string.Equals(group.Name, sampleLineGroupName, StringComparison.OrdinalIgnoreCase));
    if (match != null) return match;

    throw new JsonRpcDispatchException(
      "CIVIL3D.OBJECT_NOT_FOUND",
      $"Sample line group '{sampleLineGroupName}' was not found on alignment '{alignment.Name}'. Available: {string.Join(", ", groups.Select(g => g.Name))}.");
  }

  private static IEnumerable<SampleLineGroup> ListSampleLineGroups(Alignment alignment, Transaction transaction, string? sampleLineGroupName = null)
  {
    var result = new List<SampleLineGroup>();
    foreach (ObjectId groupId in alignment.GetSampleLineGroupIds())
    {
      var group = CivilObjectUtils.GetRequiredObject<SampleLineGroup>(transaction, groupId, OpenMode.ForRead);
      if (string.IsNullOrWhiteSpace(sampleLineGroupName) || string.Equals(group.Name, sampleLineGroupName, StringComparison.OrdinalIgnoreCase))
      {
        result.Add(group);
      }
    }

    return result;
  }

  private static IEnumerable<SectionView> EnumerateSectionViews(SampleLineGroup group, Transaction transaction)
  {
    foreach (SectionViewGroup sectionViewGroup in group.SectionViewGroups)
    {
      foreach (var sectionView in OpenSectionViews(sectionViewGroup, transaction, OpenMode.ForRead))
      {
        yield return sectionView;
      }
    }
  }

  private static IEnumerable<SectionView> OpenSectionViews(SectionViewGroup group, Transaction transaction, OpenMode openMode)
  {
    foreach (ObjectId viewId in group.GetSectionViewIds())
    {
      if (viewId != ObjectId.Null)
      {
        yield return CivilObjectUtils.GetRequiredObject<SectionView>(transaction, viewId, openMode);
      }
    }
  }

  private static int ApplySectionViewStyles(
    IReadOnlyList<SectionView> sectionViews,
    ObjectId styleId,
    ObjectId bandSetStyleId)
  {
    int updated = 0;
    foreach (var view in sectionViews)
    {
      if (!view.IsWriteEnabled)
      {
        view.UpgradeOpen();
      }

      var changed = false;
      if (styleId != ObjectId.Null)
      {
        view.StyleId = styleId;
        changed = true;
      }

      if (bandSetStyleId != ObjectId.Null)
      {
        view.Bands.ImportBandSetStyle(bandSetStyleId);
        changed = true;
      }

      if (changed)
      {
        updated++;
      }
    }

    return updated;
  }

  private static Dictionary<string, object?> MapSectionViewSummary(SectionView view, Transaction transaction)
  {
    double? station = null;
    if (!view.SampleLineId.IsNull && transaction.GetObject(view.SampleLineId, OpenMode.ForRead) is SampleLine sampleLine)
      station = Math.Round(sampleLine.Station, 3);
    return new Dictionary<string, object?>
    {
      ["name"] = view.Name,
      ["station"] = station,
      ["style"] = view.StyleName,
      ["x"] = Math.Round(view.Location.X, 3),
      ["y"] = Math.Round(view.Location.Y, 3),
    };
  }

}
