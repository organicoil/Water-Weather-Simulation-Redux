using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using WaterWeatherSimulationRedux.Main.Config;

namespace WaterWeatherSimulationRedux.Main;

public class SnowAccumService
{

    private readonly ConfigProvider configProvider;
    private readonly ILogger LOG;

    public SnowAccumService(ConfigProvider configProvider, ILogger LOG)
    {
        this.configProvider = configProvider;
        this.LOG = LOG;
    }

    // The base game has a bug with "snowAccum" config being stored as a string instead of a boolean
    // At the same time it is accessed as a boolean - which fails and default value (true) is always used
    public void FixSnowAccumConfig(ITreeAttribute worldConfig)
    {
        if (!configProvider.Config.FixSnowAccum)
        {
            LOG.Debug("[WWSR] Skipping snowAccum config fix (FixSnowAccum config is disabled)");
            return;
        }

        LOG.Debug("[WWSR] Starting snowAccum config fix...");

        bool? snowAccumConfig = worldConfig.TryGetBool("snowAccum");
        bool snowAccum;
        if (snowAccumConfig == null)
        {
            string snowAccumStr = worldConfig.GetString("snowAccum");
            snowAccum = snowAccumStr?.ToLowerInvariant().Equals("true") ?? false; // This seems more in line with how bool configs are handled by the game then bool.TryParse

            LOG.Debug($"[WWSR] Setting snowAccum config to '{snowAccum}' (as boolean)");
            worldConfig.SetBool("snowAccum", snowAccum);
        }
        else
        {
            LOG.Debug($"[WWSR] snowAccum is already saved as boolean '{worldConfig.TryGetBool("snowAccum")}'");
            snowAccum = snowAccumConfig.Value;
        }

        GlobalConstants.MeltingFreezingEnabled = snowAccum;

        LOG.Debug("[WWSR] snowAccum config fix applied");
    }

    // WeatherSimulationSnowAccum.ProcessChunks is not affected by "snowAccum" config in the base game, even though it is used to add/remove snow during chunk updates
    public void ConfigureWeatherSimulationSnowAccum(ICoreServerAPI api)
    {
        if (!configProvider.Config.FixSnowAccum)
        {
            LOG.Debug("[WWSR] Skipping snowAccumSystem configuration (FixSnowAccum config is disabled)");
            return;
        }

        LOG.Debug("[WWSR] Starting configuring snowAccumSystem...");

        WeatherSimulationSnowAccum snowAccumSystem = GetWeatherSimulationSnowAccumInstance(api);
        if (snowAccumSystem != null)
        {
            snowAccumSystem.ProcessChunks = GlobalConstants.MeltingFreezingEnabled;

            LOG.Debug("[WWSR] Finished configuring snowAccumSystem");
        }
        else
        {
            LOG.Error("[WWSR] Failed to configure snowAccumSystem (WeatherSimulationSnowAccum not found)");
        }

        GetDebugSnowAccumInfo(api); // This logs the debug info
    }

    public string GetDebugSnowAccumInfo(ICoreAPI api)
    {
        WeatherSimulationSnowAccum snowAccumSystem = GetWeatherSimulationSnowAccumInstance(api);
        string message = $"snowAccumSystem.enabled = {snowAccumSystem.enabled}"
                         + $"\nsnowAccumSystem.ProcessChunks = {snowAccumSystem.ProcessChunks}"
                         + $"\nGlobalConstants.MeltingFreezingEnabled = {GlobalConstants.MeltingFreezingEnabled}"
                         + $"\nsnowAccum = {api.World.Config.TryGetBool("snowAccum")}";

        LOG.Debug($"[WWSR] SnowAccum debug info: {message.Replace("\n", ", ")}");
        return message;
    }

    // Using reflection as there doesn't seem to be a "proper" way to access WeatherSimulationSnowAccum instance
    private WeatherSimulationSnowAccum GetWeatherSimulationSnowAccumInstance(ICoreAPI api)
    {
        WeatherSystemServer wss = api.ModLoader.GetModSystem<WeatherSystemServer>();
        object snowAccumSystem = typeof(WeatherSystemServer).GetField("snowSimSnowAccu", BindingFlags.NonPublic | BindingFlags.Instance)
                                                           ?.GetValue(wss);
        return (WeatherSimulationSnowAccum) snowAccumSystem;
    }

}
