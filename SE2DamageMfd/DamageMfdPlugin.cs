using Keen.VRage.Core;
using Keen.VRage.Core.Plugins;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace SE2DamageMfd;

/// <summary>
/// SE2 prototype: DamageMfd.
///
/// A cockpit instrument for grid damage and directional thrust capacity.
///
/// Layout (keeps game updates cheap - see the skill's "Surviving game updates"):
///   Game\      the ONLY code that touches the game: feature declarations + hooks (Game\Hooks.cs)
///              and reads/writes of game state. A game update means fixing this folder.
///   *.cs       the prototype's own logic, on plain data. No Keen.* namespaces except math.
///   SE2Core\   shared core, vendored from the skill (log, sessions, features, compat). Don't edit.
///
/// Load: SpaceEngineers2.exe "-plugins:C:\path\to\SE2DamageMfd.dll"
/// Log:  %APPDATA%\SpaceEngineers2\DamageMfd\DamageMfd*.log
/// </summary>
public class DamageMfdPlugin : IPlugin, IDisposable
{
    private readonly Timer _timer;
    private bool _installed;
    private bool _ownsTelemetry;
    private int _tickQueued;
    private int _period = 50;
    private long _nextSessionRefresh;

    private volatile bool _disposed;

    public DamageMfdPlugin(PluginHost host)
    {
        // Keep the constructor tiny. The game relaunches itself once at startup, so this runs in
        // a bootstrapper process too, long before the engine or Avalonia exist. Never patch,
        // bind ports or touch game/Avalonia types here.
        Log.Init("DamageMfd");
        Log.Write("Plugin loaded.");
        _timer = new Timer(_ => Pump(), null, 2000, _period);
    }

    private void Pump()
    {
        try
        {
            // Only the process that brings up the engine gets past this check.
            if (!_disposed && VRageCore.HasValue)
            {
                // Game state is only safe to touch on the engine thread: queue a poll there.
                if (Interlocked.CompareExchange(ref _tickQueued, 1, 0) == 0)
                {
                    try { Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(Update); }
                    catch
                    {
                        Interlocked.Exchange(ref _tickQueued, 0);
                        throw;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Pump error: {ex.Message}");
        }
        Log.Flush();
    }

    private void Update()
    {
        try
        {
            if (_disposed) return;
            if (!_installed)
            {
                _installed = true;
                _ownsTelemetry = PluginModuleGate.TryClaim(PluginModuleGate.Telemetry, "standalone telemetry");
                if (_ownsTelemetry)
                {
                    try { Feature.InstallAll(new HarmonyLib.Harmony("se2.damagemfd")); }
                    catch (Exception ex) { _ownsTelemetry = false; Log.Write($"Install failed: {ex}"); }
                    if (_ownsTelemetry) Game.RadioTelemetry.ShareFlightSensors(true);
                }
            }
            if (!_ownsTelemetry) return;
            long now = Environment.TickCount64;
            if (now >= _nextSessionRefresh)
            {
                _nextSessionRefresh = now + 50;
                try { Sessions.Refresh(); }
                catch (Exception ex) { Log.Write($"Session refresh failed: {ex.Message}"); }
            }
            Game.Hooks.Tick();
            int period = Game.Hooks.PumpPeriodMilliseconds;
            if (!_disposed && period != _period && _timer.Change(period, period))
                _period = period;
        }
        catch (ObjectDisposedException) when (_disposed) { }
        finally { Interlocked.Exchange(ref _tickQueued, 0); }
    }

    public void Dispose()
    {
        _disposed = true;
        if (_ownsTelemetry) Game.RadioTelemetry.ShareFlightSensors(false);
        _timer.Dispose();
        Log.Close();
    }
}


