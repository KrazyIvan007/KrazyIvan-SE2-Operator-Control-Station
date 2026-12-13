namespace SE2Core;

internal static class PluginModuleGate
{
    internal const string Input = "input";
    internal const string Telemetry = "telemetry";

    // Each DLL has its own static fields. Use the runtime's shared domain and a shared monitor.
    internal static bool TryClaim(string module, string owner)
    {
        var domain = AppDomain.CurrentDomain;
        lock (string.Intern("KrazyIvan.SE2OCS.PluginModules"))
        {
            string key = $"KrazyIvan.SE2OCS.PluginModules.{module}";
            if (domain.GetData(key) is string existing)
            {
                Log.Write($"{module} hooks already owned by {existing}. Skipping duplicate module in {owner}.");
                return false;
            }
            string standalone = module == Input ? "SE2VkbHosas" : "SE2DamageMfd";
            if (domain.GetAssemblies().Any(assembly =>
                assembly.GetName().Name is { } name && (name == standalone || name == "SE2OCS") &&
                assembly.GetType(typeof(PluginModuleGate).FullName!, throwOnError: false) == null))
            {
                Log.Write($"{module} module skipped in {owner} because a legacy plugin that provides it is loaded.");
                return false;
            }
            domain.SetData(key, owner);
            return true;
        }
    }
}
