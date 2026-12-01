using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil.ApplicationServices;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using App = Autodesk.AutoCAD.ApplicationServices.Application;

namespace Civil3DMcpPlugin;

public static class CivilExecution
{
  private static readonly SemaphoreSlim HostExecutionGate = new(1, 1);

  // Below the 120 s MCP command timeout so the caller gets the plugin's own error.
  private static readonly TimeSpan IdleStartTimeout = TimeSpan.FromSeconds(90);

  // Opt-in until verified live: a document lock that names a command is meant to make AutoCAD record the
  // write as its own UNDO group (plain LockDocument() writes merge into whatever group is open, so
  // drawing undo could not take back a plugin operation).
  private const string UndoGroupCommandName = "MCPITZA";
  private static readonly bool UndoGroupsEnabled =
    string.Equals(Environment.GetEnvironmentVariable("CIVIL3D_MCP_UNDO_GROUPS"), "true", StringComparison.OrdinalIgnoreCase);

  // Reads and writes run on the main thread from Application.Idle (application context),
  // not through ExecuteInCommandContextAsync: any operation that triggers a deferred Civil 3D
  // build (corridor-surface TIN on Commit or on read, assembly geometry, ...) leaves AutoCAD's
  // command context open forever, which either hung the plugin awaiting it or kept AutoCAD from
  // running the next command-context callback.
  public static async Task<T> ExecuteAsync<T>(Func<Document, CivilDocument, Database, Transaction, T> action, bool write)
  {
    return await ExecuteSerializedAsync(async () =>
    {
      // AsyncLocal request state does not flow into the Idle handler; capture it here.
      var expectedDrawingIdentity = PluginRuntime.GetExpectedDrawingIdentity();
      return await RunOnIdleAsync(() => RunInTransaction(action, write, expectedDrawingIdentity));
    });
  }

  // Sends a command line to AutoCAD and completes when that command ends. SendStringToExecute
  // only queues the command, so returning right after it reported success before it ran.
  public static async Task<bool> RunCommandAsync(string commandName, string commandLine, TimeSpan timeout)
  {
    return await ExecuteSerializedAsync(async () =>
    {
      var expectedDrawingIdentity = PluginRuntime.GetExpectedDrawingIdentity();
      var ended = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
      Document? doc = null;

      void OnEnded(object? sender, CommandEventArgs e)
      {
        if (string.Equals(e.GlobalCommandName, commandName, StringComparison.OrdinalIgnoreCase))
          ended.TrySetResult(true);
      }

      void OnCancelled(object? sender, CommandEventArgs e)
      {
        if (string.Equals(e.GlobalCommandName, commandName, StringComparison.OrdinalIgnoreCase))
          ended.TrySetResult(false);
      }

      await RunOnIdleAsync(() =>
      {
        doc = App.DocumentManager.MdiActiveDocument ?? throw new JsonRpcDispatchException("CIVIL3D.NO_DRAWING", "No active drawing is open in Civil 3D.");
        EnsureExpectedDrawing(doc, expectedDrawingIdentity);
        doc.CommandEnded += OnEnded;
        doc.CommandCancelled += OnCancelled;
        doc.CommandFailed += OnCancelled;
        doc.SendStringToExecute(commandLine, true, false, false);
        return true;
      });

      try
      {
        var finished = await Task.WhenAny(ended.Task, Task.Delay(timeout));
        if (finished != ended.Task)
          throw new JsonRpcDispatchException(
            "CIVIL3D.COMMAND_FAILED",
            $"Command {commandName} did not finish within {timeout.TotalSeconds:F0} s.");
        return await ended.Task;
      }
      finally
      {
        if (doc != null)
        {
          doc.CommandEnded -= OnEnded;
          doc.CommandCancelled -= OnCancelled;
          doc.CommandFailed -= OnCancelled;
        }
      }
    });
  }

  private static async Task<T> RunOnIdleAsync<T>(Func<T> work)
  {
    var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
    var started = 0;

    void OnIdle(object? sender, EventArgs e)
    {
      App.Idle -= OnIdle;
      if (Interlocked.Exchange(ref started, 1) != 0) return;
      try
      {
        completion.TrySetResult(work());
      }
      catch (Exception ex)
      {
        completion.TrySetException(ex);
      }
    }

    App.Idle += OnIdle;
    var finished = await Task.WhenAny(completion.Task, Task.Delay(IdleStartTimeout));
    if (finished != completion.Task)
    {
      App.Idle -= OnIdle;
      if (Interlocked.Exchange(ref started, 1) == 0)
      {
        var dialogs = HostWindows.GetModalDialogTitles();
        throw new JsonRpcDispatchException(
          "CIVIL3D.COMMAND_FAILED",
          dialogs.Count > 0
            ? $"Civil 3D did not become idle within {IdleStartTimeout.TotalSeconds:F0} s because a modal dialog is open ({string.Join(", ", dialogs.Select(title => $"'{title}'"))}); close it in Civil 3D and retry. The operation was not run."
            : $"Civil 3D did not become idle within {IdleStartTimeout.TotalSeconds:F0} s; the operation was not run.");
      }
      // The work already started on the main thread; wait for its real outcome.
    }
    return await completion.Task;
  }

  // Not serialized with the host gate: health must answer while an operation runs, and a busy main thread is what it reports.
  public static async Task<bool> ProbeIdleAsync(TimeSpan timeout)
  {
    var reached = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    void OnIdle(object? sender, EventArgs e)
    {
      App.Idle -= OnIdle;
      reached.TrySetResult(true);
    }

    App.Idle += OnIdle;
    var finished = await Task.WhenAny(reached.Task, Task.Delay(timeout));
    if (finished == reached.Task) return true;
    App.Idle -= OnIdle;
    return false;
  }

  private static void EnsureExpectedDrawing(Document doc, string? expectedDrawingIdentity)
  {
    var activeDrawingIdentity = PluginRuntime.GetDrawingIdentity(doc);
    if (!string.IsNullOrWhiteSpace(expectedDrawingIdentity) &&
        !string.Equals(expectedDrawingIdentity, activeDrawingIdentity, StringComparison.OrdinalIgnoreCase))
    {
      throw new JsonRpcDispatchException(
        "CIVIL3D.CONFLICT",
        $"The active drawing changed from '{expectedDrawingIdentity}' to '{activeDrawingIdentity}' while the operation was queued. No drawing changes were made.");
    }
  }

  private static T RunInTransaction<T>(
    Func<Document, CivilDocument, Database, Transaction, T> action,
    bool write,
    string? expectedDrawingIdentity)
  {
    var doc = App.DocumentManager.MdiActiveDocument ?? throw new JsonRpcDispatchException("CIVIL3D.NO_DRAWING", "No active drawing is open in Civil 3D.");
    EnsureExpectedDrawing(doc, expectedDrawingIdentity);
    var civilDoc = CivilApplication.ActiveDocument ?? throw new JsonRpcDispatchException("CIVIL3D.NO_DRAWING", "No active Civil 3D document is available.");
    var database = doc.Database;

    using var documentLock = write && UndoGroupsEnabled
      ? doc.LockDocument(DocumentLockMode.Write, UndoGroupCommandName, UndoGroupCommandName, false)
      : doc.LockDocument();
    using var transaction = database.TransactionManager.StartTransaction();

    var result = action(doc, civilDoc, database, transaction);

    if (write)
    {
      transaction.Commit();
    }

    return result;
  }

  // For work that needs no active document (e.g. DocumentManager.Add from the Start tab):
  // ExecuteInCommandContextAsync never runs its callback when no drawing is open.
  public static Task<T> RunInApplicationContextAsync<T>(Func<T> work)
  {
    return ExecuteSerializedAsync(() => RunOnIdleAsync(work));
  }

  public static Task<T> ReadAsync<T>(Func<Document, CivilDocument, Database, Transaction, T> action)
  {
    return ExecuteAsync(action, false);
  }

  public static Task<T> WriteAsync<T>(Func<Document, CivilDocument, Database, Transaction, T> action)
  {
    return ExecuteAsync(action, true);
  }

  private static async Task<T> ExecuteSerializedAsync<T>(Func<Task<T>> action)
  {
    var cancellationToken = PluginRuntime.GetCurrentRequestCancellationToken();
    PluginRuntime.QueueHostOperation();
    var started = false;

    try
    {
      await HostExecutionGate.WaitAsync(cancellationToken);
      started = true;
      PluginRuntime.StartHostOperation();
      cancellationToken.ThrowIfCancellationRequested();
      return await action();
    }
    finally
    {
      if (started)
      {
        PluginRuntime.CompleteHostOperation();
        HostExecutionGate.Release();
      }
      else
      {
        PluginRuntime.CancelQueuedHostOperation();
      }
    }
  }
}

internal static class HostWindows
{
  private const uint GwOwner = 4;

  private delegate bool EnumWindowsProc(IntPtr window, IntPtr lParam);

  [DllImport("user32.dll")]
  private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

  [DllImport("user32.dll")]
  private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

  [DllImport("user32.dll")]
  private static extern bool IsWindowVisible(IntPtr window);

  [DllImport("user32.dll")]
  private static extern bool IsWindowEnabled(IntPtr window);

  [DllImport("user32.dll")]
  private static extern IntPtr GetWindow(IntPtr window, uint command);

  [DllImport("user32.dll", CharSet = CharSet.Unicode)]
  private static extern int GetWindowText(IntPtr window, StringBuilder text, int maxCount);

  [DllImport("user32.dll", CharSet = CharSet.Unicode)]
  private static extern int GetClassName(IntPtr window, StringBuilder text, int maxCount);

  // A modal dialog disables its owner, so a disabled main window is the signal; palettes and tooltips are owned too but leave it enabled.
  public static List<string> GetModalDialogTitles()
  {
    var titles = new List<string>();
    try
    {
      using var process = Process.GetCurrentProcess();
      var mainWindow = process.MainWindowHandle;
      if (mainWindow == IntPtr.Zero || IsWindowEnabled(mainWindow)) return titles;
      var processId = (uint)process.Id;
      EnumWindows((window, _) =>
      {
        GetWindowThreadProcessId(window, out var owner);
        if (owner != processId || window == mainWindow || !IsWindowVisible(window) || !IsWindowEnabled(window)) return true;
        if (GetWindow(window, GwOwner) == IntPtr.Zero) return true;
        var className = new StringBuilder(256);
        GetClassName(window, className, className.Capacity);
        var text = new StringBuilder(512);
        GetWindowText(window, text, text.Capacity);
        if (text.Length > 0) titles.Add(text.ToString());
        else if (className.ToString() == "#32770") titles.Add("(untitled dialog)");
        return true;
      }, IntPtr.Zero);
      if (titles.Count == 0) titles.Add("(main window disabled)");
    }
    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or EntryPointNotFoundException)
    {
    }
    return titles;
  }
}
