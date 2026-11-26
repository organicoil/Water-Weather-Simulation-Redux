using System;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using WaterWeatherSimulationRedux.Main.Config;

namespace WaterWeatherSimulationRedux.Main;

//TODO: (*) Add periodic updates outside of chunk load
//TODO: (*) Handle waterlogged blocks

public class ModSystem : Vintagestory.API.Common.ModSystem
{

    private const string ICE_BLOCK_PATH = "lakeice";
    private const string WATER_BLOCK_PATH = "water-still-7";

    private ConfigProvider configProvider;

    private TemperatureService temperatureService;
    private SnowAccumService snowAccumService;

    private ILogger LOG;
    private IWorldAccessor world;
    private IGameCalendar calendar;
    private IBulkBlockAccessor bulkBlockAccessor;

    private int iceBlockId;
    private int waterBlockId;

    //-------- Config/Initialization --------

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

    public override void AssetsFinalize(ICoreAPI api)
    {
        try
        {
            LOG = api.Logger;
            LOG.Debug("[WWSR] Starting pre-initialization...");

            configProvider = new ConfigProvider();
            configProvider.LoadConfig(api);

            temperatureService = new TemperatureService(configProvider);
            snowAccumService = new SnowAccumService(configProvider, LOG);

            world = api.World;
            calendar = world.Calendar;
            bulkBlockAccessor = world.GetBlockAccessorMapChunkLoading(false);

            snowAccumService.FixSnowAccumConfig(api.World.Config);
            InitBlocks(api);

            LOG.Debug("[WWSR] Pre-initialization complete");
        }
        catch (Exception e)
        {
            api.Logger.Error("[WWSR] Failed to pre-initialize");
            api.Logger.Error(e);
        }
    }

    private void InitBlocks(ICoreAPI api)
    {
        Block iceBlock = api.World.GetBlock(AssetLocation.Create(ICE_BLOCK_PATH));
        Block waterBlock = api.World.GetBlock(AssetLocation.Create(WATER_BLOCK_PATH));
        if (iceBlock == null)
        {
            throw new Exception($"[WWSR] Ice block not found ('{ICE_BLOCK_PATH}')");
        }
        if (waterBlock == null)
        {
            throw new Exception($"[WWSR] Water block not found ('{WATER_BLOCK_PATH}')");
        }
        iceBlockId = iceBlock.BlockId;
        waterBlockId = waterBlock.BlockId;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        try
        {
            LOG.Debug("[WWSR] Starting initialization...");

            RegisterCommands(api);

            snowAccumService.ConfigureWeatherSimulationSnowAccum(api);

            if (configProvider.Config.RespectSnowAccum && !GlobalConstants.MeltingFreezingEnabled)
            {
                LOG.Debug("[WWSR] Skipping event subscriptions due to disabled snowAccum config");
                return;
            }

            api.Event.BeginChunkColumnLoadChunkThread += EventOnBeginChunkColumnLoadChunkThread;

            LOG.Debug("[WWSR] Initialization complete");
        }
        catch (Exception e)
        {
            api.Logger.Error("[WWSR] Failed to initialize");
            api.Logger.Error(e);
        }
    }

    private void RegisterCommands(ICoreServerAPI api)
    {
        api.ChatCommands
           .Create("wwsrconfig")
           .WithDescription("Mod: Water Weather Simulation Redux\n\nReturns current mod config values")
           .RequiresPrivilege(Privilege.controlserver)
           .HandleWith(_ => TextCommandResult.Success(GetDebugConfigInfo()));

        api.ChatCommands
           .Create("wwsrconfigreload")
           .WithDescription("Mod: Water Weather Simulation Redux\n\nReloads mod config")
           .RequiresPrivilege(Privilege.controlserver)
           .HandleWith(_ => TextCommandResult.Success(ReloadConfig(api)));

        api.ChatCommands
           .Create("wwsrchecksnowaccum")
           .WithDescription("Mod: Water Weather Simulation Redux\n\nReturns debug values related to snowAccum")
           .RequiresPrivilege(Privilege.controlserver)
           .HandleWith(_ => TextCommandResult.Success(snowAccumService.GetDebugSnowAccumInfo(api)));

        api.ChatCommands
           .Create("wwsrcheckpos")
           .WithDescription("Mod: Water Weather Simulation Redux\n\nReturns debug info for the provided position")
           .RequiresPrivilege(Privilege.controlserver)
           .WithArgs(new WorldPositionArgParser("pos", api, true))
           .HandleWith(args => TextCommandResult.Success(GetDebugPositionInfo(api, args)));
    }

    private string GetDebugConfigInfo()
    {
        return $"WWSR config:\n{configProvider.Config.ToString().Replace(", ", "\n")}";
    }

    private string ReloadConfig(ICoreServerAPI api)
    {
        configProvider.LoadConfig(api);
        return "WWSR config reloaded";
    }

    private string GetDebugPositionInfo(ICoreServerAPI api, TextCommandCallingArgs args)
    {
        IBlockAccessor blockAccessor = api.World.BlockAccessor;

        Vec3d pos = (Vec3d) args.Parsers[0].GetValue();
        BlockPos blockPos = new BlockPos(pos.XInt, pos.YInt, pos.ZInt);

        Block block = blockAccessor.GetBlock(blockPos);

        float temperature = temperatureService.GetTemperature(blockPos, blockAccessor, calendar);

        int rawRainMapHeight = blockAccessor.GetRainMapHeightAt(blockPos);
        int mapSizeY = blockAccessor.MapSizeY;
        int seaLevel = api.World.SeaLevel;
        int rainMapHeight = GetMapRainHeight(blockPos, blockAccessor, seaLevel);

        string message = $"Block: '{block}'"
                         + $"\nPosition: '{blockPos.ToLocalPosition(api)}' ('{blockPos}')"
                         + $"\nTemperature: {temperature} ({configProvider.Config.MeasurementType})"
                         + $"\nMeltFreezeInfo: {GetDebugTemperatureInfo(block, temperature)}"
                         + $"\nRawRainMapHeight: {rawRainMapHeight}"
                         + $"\nComputedRainMapHeight: {rainMapHeight}"
                         + $"\nMapSizeY: {mapSizeY}"
                         + $"\nSeaLevel: {seaLevel}"
                         + $"\nRainMapHeightInfo: {GetDebugRainHeightInfo(blockPos, rainMapHeight)}";

        LOG.Debug($"[WWSR] Position debug info: {message.Replace("\n", ", ")}");
        return message;
    }

    private string GetDebugTemperatureInfo(Block block, float temperature)
    {
        if (block.BlockId == waterBlockId)
        {
            return temperature < configProvider.Config.FreezingTemperature
                       ? "Water block below freezing temperature (freezable)"
                       : "Water block above freezing temperature";
        }

        if (block.BlockId == iceBlockId)
        {
            return temperature > configProvider.Config.MeltingTemperature
                       ? "Ice block above melting temperature (meltable)"
                       : "Ice block below melting temperature";
        }

        return "Not supported block ID";
    }

    private string GetDebugRainHeightInfo(BlockPos blockPos, int rainMapHeight)
    {
        if (blockPos.Y == rainMapHeight)
        {
            return "Block is on rain height";
        }
        if (blockPos.Y > rainMapHeight)
        {
            return $"Block is {blockPos.Y - rainMapHeight} above rain height";
        }
        return $"Block is {rainMapHeight - blockPos.Y} below rain height";
    }

    //-------- Events --------

    private void EventOnBeginChunkColumnLoadChunkThread(IServerMapChunk mapChunk, int chunkX, int chunkZ, IWorldChunk[] chunks)
    {
        try
        {
            bulkBlockAccessor.SetChunks(new Vec2i(chunkX, chunkZ), chunks);

            ProcessChunkBlocks(chunkX, chunkZ);

            bulkBlockAccessor.Commit();
        }
        catch (Exception e)
        {
            LOG.Error($"[WWSR] Failed to process chunk (chunkX: {chunkX}, chunkZ: {chunkZ})");
            LOG.Error(e);
        }
    }

    private void ProcessChunkBlocks(int chunkX, int chunkZ)
    {
        BlockPos blockPos = new BlockPos(0, 0, 0, 0);
        for (int x = chunkX * 32; x < chunkX * 32 + 32; x++)
        {
            for (int z = chunkZ * 32; z < chunkZ * 32 + 32; z++)
            {
                try
                {
                    UpdateBlockPos(blockPos, x, z);
                    ProcessBlock(blockPos);
                }
                catch (Exception e)
                {
                    LOG.Error($"[WWSR] Failed to process coords (x: {x}, z: {z})");
                    LOG.Error(e);
                }
            }
        }
    }

    private void UpdateBlockPos(BlockPos blockPos, int x, int z)
    {
        blockPos.X = x;
        blockPos.Z = z;
        blockPos.Y = GetMapRainHeight(blockPos, bulkBlockAccessor, world.SeaLevel);
    }

    private int GetMapRainHeight(BlockPos blockPos, IBlockAccessor blockAccessor, int seaLevel)
    {
        int rainHeight = blockAccessor.GetRainMapHeightAt(blockPos);
        if (rainHeight >= blockAccessor.MapSizeY) // Rain map height may return value out of world.
        {
            rainHeight = seaLevel - 1;
        }
        return rainHeight;
    }

    private void ProcessBlock(BlockPos blockPos)
    {
        Block block = bulkBlockAccessor.GetBlock(blockPos, BlockLayersAccess.Fluid);
        if (block.BlockId != waterBlockId && block.BlockId != iceBlockId)
        {
            return;
        }

        float temperature = temperatureService.GetTemperature(blockPos, bulkBlockAccessor, calendar);

        if (block.BlockId == waterBlockId && temperature < configProvider.Config.FreezingTemperature)
        {
            bulkBlockAccessor.SetBlock(iceBlockId, blockPos, BlockLayersAccess.Fluid);
        }
        else if (block.BlockId == iceBlockId && temperature > configProvider.Config.MeltingTemperature)
        {
            bulkBlockAccessor.SetBlock(waterBlockId, blockPos, BlockLayersAccess.Fluid);
        }
    }

}
