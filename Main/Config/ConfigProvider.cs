using Vintagestory.API.Common;

namespace WaterWeatherSimulationRedux.Main.Config;

public class ConfigProvider
{

    private const string CONFIG_FILE_NAME = "water_weather_simulation_redux.json";

    public ModConfig Config { get; set; }

    public void LoadConfig(ICoreAPI api)
    {
        api.Logger.Debug($"[WWSR] Starting to load config ('{CONFIG_FILE_NAME}')...");

        try
        {
            Config = api.LoadModConfig<ModConfig>(CONFIG_FILE_NAME);
        }
        catch
        {
            Config = null;
        }

        if (Config == null)
        {
            api.Logger.Debug($"[WWSR] Config file not found or is invalid ('{CONFIG_FILE_NAME}'), a default config will be used");
            Config = new ModConfig();
        }

        // Always save to file so that newly added properties are added to the file
        api.StoreModConfig(Config, CONFIG_FILE_NAME);

        api.Logger.Debug($"[WWSR] Config loaded and saved to file ('{CONFIG_FILE_NAME}'). Values: {Config}");
    }

}
