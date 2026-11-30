using System;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using WaterWeatherSimulationRedux.Main.Config;

namespace WaterWeatherSimulationRedux.Main;

//TODO: (*) Add periodic updates outside of chunk load
//TODO: (?) Handle waterlogged blocks
public class ModSystem : Vintagestory.API.Common.ModSystem
{

    private const string LAKE_ICE_BLOCK_PATH = "lakeice";
    private const string WATER_BLOCK_PATH = "water-still-7";

    private const int DEFAULT_BLOCK_POS_DIMENSION = 0;

    private ConfigProvider configProvider;

    private TemperatureService temperatureService;
    private SnowAccumService snowAccumService;

    private ILogger LOG;
    private IWorldAccessor world;
    private IBulkBlockAccessor bulkBlockAccessor;

    private int lakeIceBlockId;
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
        Block lakeIceBlock = api.World.GetBlock(AssetLocation.Create(LAKE_ICE_BLOCK_PATH));
        Block waterBlock = api.World.GetBlock(AssetLocation.Create(WATER_BLOCK_PATH));
        if (lakeIceBlock == null)
        {
            throw new Exception($"[WWSR] Ice block not found ('{LAKE_ICE_BLOCK_PATH}')");
        }
        if (waterBlock == null)
        {
            throw new Exception($"[WWSR] Water block not found ('{WATER_BLOCK_PATH}')");
        }
        lakeIceBlockId = lakeIceBlock.BlockId;
        waterBlockId = waterBlock.BlockId;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        try
        {
            LOG.Debug("[WWSR] Starting initialization...");

            RegisterCommands(api);

            snowAccumService.ConfigureWeatherSimulationSnowAccum(api);

            if (!configProvider.Config.RespectSnowAccum || GlobalConstants.MeltingFreezingEnabled)
            {
                api.Event.BeginChunkColumnLoadChunkThread += EventOnBeginChunkColumnLoadChunkThread;
            }
            else
            {
                LOG.Debug("[WWSR] Skipping ChunkColumnLoadChunkThread event subscriptions due to disabled snowAccum config");
            }

            LOG.Debug("[WWSR] Initialization complete");
        }
        catch (Exception e)
        {
            api.Logger.Error("[WWSR] Failed to initialize");
            api.Logger.Error(e);
        }
    }

    //-------- Commands --------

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

        api.ChatCommands
           .Create("wwsrlocalpos")
           .WithDescription("Mod: Water Weather Simulation Redux\n\nConverts from global to local coords")
           .RequiresPrivilege(Privilege.controlserver)
           .WithArgs(new IntArgParser("x", 0, true),
                     new IntArgParser("z", 0, true))
           .HandleWith(args => TextCommandResult.Success(GetLocalPosition(api, args)));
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
        IGameCalendar calendar = api.World.Calendar;

        Vec3d pos = (Vec3d) args.Parsers[0].GetValue();
        BlockPos blockPos = new BlockPos(pos.XInt, pos.YInt, pos.ZInt, DEFAULT_BLOCK_POS_DIMENSION);

        Block fluidBlock = blockAccessor.GetBlock(blockPos, BlockLayersAccess.Fluid);
        Block solidBlock = blockAccessor.GetBlock(blockPos, BlockLayersAccess.Solid);

        float temperature = temperatureService.GetTemperature(blockPos, blockAccessor, calendar);

        int rawRainHeight = blockAccessor.GetRainMapHeightAt(blockPos);
        int mapSizeY = blockAccessor.MapSizeY;
        int seaLevel = api.World.SeaLevel;
        int rainHeight = GetRainHeight(blockPos.X, blockPos.Z, blockAccessor, seaLevel);
        int realRainHeight = configProvider.Config.CheckRainHeight ? GetDebugRealRainHeight(blockPos, rainHeight, blockAccessor) : rainHeight;

        string message = $"\nPosition: '{blockPos.ToLocalPosition(api)}' ('{blockPos}')"
                         + $"\nFluidBlock: '{fluidBlock}' (Missing: {fluidBlock.IsMissing})"
                         + $"\nSolidBlock: '{solidBlock}' (Missing: {solidBlock.IsMissing})"
                         + $"\nTemperature: {temperature} ({configProvider.Config.MeasurementType})"
                         + $"\nTemperatureInfo: {GetDebugTemperatureInfo(fluidBlock, temperature)}"
                         + $"\nRainHeight: {rainHeight} (Raw: {rawRainHeight}; MapSizeY: {mapSizeY}; SeaLevel: {seaLevel})"
                         + (configProvider.Config.CheckRainHeight ? $"\nRealRainHeight: {realRainHeight}" : "")
                         + $"\nRainHeightInfo: {GetDebugRainHeightInfo(blockPos, realRainHeight)}";

        LOG.Debug($"[WWSR] Position debug info: {message.Replace("\n", ", ")}");
        return message;
    }

    private string GetDebugTemperatureInfo(Block block, float temperature)
    {
        if (block.BlockId == waterBlockId)
        {
            return temperature < configProvider.Config.FreezingTemperature
                       ? "Water block below freezing temperature"
                       : "Water block above freezing temperature";
        }

        if (block.BlockId == lakeIceBlockId)
        {
            return temperature > configProvider.Config.MeltingTemperature
                       ? "Lake ice block above melting temperature"
                       : "Lake ice block below melting temperature";
        }

        return "Not supported block type";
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

    private int GetDebugRealRainHeight(BlockPos blockPos, int rainHeight, IBlockAccessor blockAccessor)
    {
        BlockPos outPos = blockPos.Copy();
        GetRealRainHeightBlock(blockPos.X, blockPos.Z, rainHeight, outPos, blockAccessor);
        return outPos.Y;
    }

    private string GetLocalPosition(ICoreServerAPI api, TextCommandCallingArgs args)
    {
        int x = (int) args.Parsers[0].GetValue();
        int z = (int) args.Parsers[1].GetValue();

        BlockPos blockPos = new BlockPos(x, 0, z, DEFAULT_BLOCK_POS_DIMENSION);
        Vec3i localPos = blockPos.ToLocalPosition(api);
        return $"Local position: [{localPos.X}, {localPos.Z}]";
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
        BlockPos blockPos = new BlockPos(0, 0, 0, DEFAULT_BLOCK_POS_DIMENSION);
        for (int x = chunkX * 32; x < chunkX * 32 + 32; x++)
        {
            for (int z = chunkZ * 32; z < chunkZ * 32 + 32; z++)
            {
                try
                {
                    ProcessCoords(x, z, blockPos);
                }
                catch (Exception e)
                {
                    LOG.Error($"[WWSR] Failed to process coords (x: {x}, z: {z})");
                    LOG.Error(e);
                }
            }
        }
    }

    private void ProcessCoords(int x, int z, BlockPos blockPos)
    {
        int rainHeight = GetRainHeight(x, z, bulkBlockAccessor, world.SeaLevel);

        Block block = configProvider.Config.CheckRainHeight
                          ? GetRealRainHeightBlock(x, z, rainHeight, blockPos, bulkBlockAccessor)
                          : GetBlock(x, z, rainHeight, blockPos);

        ProcessBlock(blockPos, block);
    }

    private int GetRainHeight(int x, int z, IBlockAccessor blockAccessor, int seaLevel)
    {
        int rainHeight = blockAccessor.GetRainMapHeightAt(x, z);
        if (rainHeight >= blockAccessor.MapSizeY) // Rain map height may return value out of world.
        {
            rainHeight = seaLevel - 1;
        }
        return rainHeight;
    }

    private Block GetRealRainHeightBlock(int x,
                                         int z,
                                         int rainHeight,
                                         BlockPos blockPos,
                                         IBlockAccessor blockAccessor)
    {
        blockPos.X = x;
        blockPos.Z = z;

        bool searchUp;

        blockPos.Y = rainHeight + 1;
        Block blockAbove = blockAccessor.GetBlock(blockPos, BlockLayersAccess.FluidOrSolid);
        if (blockAbove.Id != 0 && !blockAbove.RainPermeable)
        {
            searchUp = true;

            LOG.Debug($"[WWSR] Incorrect rain height ({rainHeight}) detected on [{x}, {z}] - block above rain height is non-air and non-rain-permeable, searching UP");
        }
        else
        {
            blockPos.Y = rainHeight;
            Block blockCurrent = blockAccessor.GetBlock(blockPos, BlockLayersAccess.FluidOrSolid);
            if (blockCurrent.Id == 0 || blockCurrent.RainPermeable)
            {
                searchUp = false;

                LOG.Debug($"[WWSR] Incorrect rain height ({rainHeight}) detected on [{x}, {z}] - block on rain height is {(blockCurrent.Id == 0 ? "air" : "rain-permeable")}, searching DOWN");
            }
            else
            {
                return blockCurrent;
            }
        }

        if (searchUp)
        {
            Block block = null;
            Block blockPrev;

            do
            {
                blockPrev = block ?? blockAbove;

                blockPos.Y++;
                block = blockAccessor.GetBlock(blockPos, BlockLayersAccess.FluidOrSolid);
            }
            while (block.Id != 0);

            LOG.Debug($"[WWSR] Real rain height for [{x}, {z}] is {blockPos.Y}");

            blockPos.Y--;
            return blockPrev;
        }
        else
        {
            Block block;

            do
            {
                blockPos.Y--;
                block = blockAccessor.GetBlock(blockPos, BlockLayersAccess.FluidOrSolid);
            }
            while (block.Id == 0);

            LOG.Debug($"[WWSR] Real rain height for [{x}, {z}] is {blockPos.Y}");

            return block;
        }
    }

    private Block GetBlock(int x, int z, int rainHeight, BlockPos blockPos)
    {
        blockPos.X = x;
        blockPos.Z = z;
        blockPos.Y = rainHeight;

        return bulkBlockAccessor.GetBlock(blockPos, BlockLayersAccess.FluidOrSolid);
    }

    private void ProcessBlock(BlockPos blockPos, Block block)
    {
        if (block.BlockId != waterBlockId && block.BlockId != lakeIceBlockId)
        {
            return;
        }

        float temperature = temperatureService.GetTemperature(blockPos, bulkBlockAccessor, world.Calendar);

        if (block.BlockId == waterBlockId && temperature < configProvider.Config.FreezingTemperature)
        {
            bulkBlockAccessor.SetBlock(lakeIceBlockId, blockPos, BlockLayersAccess.Fluid);
        }
        else if (block.BlockId == lakeIceBlockId && temperature > configProvider.Config.MeltingTemperature)
        {
            bulkBlockAccessor.SetBlock(waterBlockId, blockPos, BlockLayersAccess.Fluid);
        }
    }

}
