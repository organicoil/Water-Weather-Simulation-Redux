using System;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using WaterWeatherSimulationRedux.Main.Config;

namespace WaterWeatherSimulationRedux.Main;

public class TemperatureService
{

    private readonly ConfigProvider configProvider;

    public TemperatureService(ConfigProvider configProvider)
    {
        this.configProvider = configProvider;
    }

    public float GetTemperature(BlockPos blockPos, IBlockAccessor blockAccessor, IGameCalendar calendar)
    {
        return configProvider.Config.MeasurementType switch
               {
                   "now" => GetCurrentTemperature(blockPos, blockAccessor, calendar),
                   "specific_hour" => GetSpecificHourTemperature(blockPos, blockAccessor, calendar),
                   _ => GetDailyAverageTemperature(blockPos, blockAccessor, calendar)
               };
    }

    private float GetCurrentTemperature(BlockPos blockPos, IBlockAccessor blockAccessor, IGameCalendar calendar)
    {
        return blockAccessor.GetClimateAt(blockPos, EnumGetClimateMode.ForSuppliedDate_TemperatureRainfallOnly, calendar.TotalDays).Temperature;
    }

    private float GetSpecificHourTemperature(BlockPos blockPos, IBlockAccessor blockAccessor, IGameCalendar calendar)
    {
        int day = GetCurrentDay(calendar);
        double time = GetTime(configProvider.Config.SpecificHour);

        return GetSpecificHourTemperature(blockPos, day, time, blockAccessor);
    }

    private float GetDailyAverageTemperature(BlockPos blockPos, IBlockAccessor blockAccessor, IGameCalendar calendar)
    {
        int day = GetCurrentDay(calendar);

        return GetDailyAverageTemperature(blockPos, day, blockAccessor);
    }

    private float GetDailyAverageTemperature(BlockPos blockPos, int day, IBlockAccessor blockAccessor)
    {
        double interval = Math.Min(configProvider.Config.AverageIntervalHours, 12);
        int intervalCount = (int) (24 / interval);

        float[] temperatureValues = new float[intervalCount];
        for (int i = 0; i < intervalCount; i++)
        {
            double time = GetTime(interval * i);
            temperatureValues[i] = GetSpecificHourTemperature(blockPos, day, time, blockAccessor);
        }

        return temperatureValues.Average();
    }

    private float GetSpecificHourTemperature(BlockPos blockPos, int day, double time, IBlockAccessor blockAccessor)
    {
        return blockAccessor.GetClimateAt(blockPos, EnumGetClimateMode.ForSuppliedDate_TemperatureRainfallOnly, day + time).Temperature;
    }

    private int GetCurrentDay(IGameCalendar calendar)
    {
        return (int) calendar.TotalDays;
    }

    private double GetTime(double hours)
    {
        return Math.Clamp(hours, 0, 23.9) / 24;
    }

}
