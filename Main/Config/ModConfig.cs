namespace WaterWeatherSimulationRedux.Main.Config;

public class ModConfig
{

    public float FreezingTemperature { get; set; } = -4;
    public float MeltingTemperature { get; set; } = 4;

    public string MeasurementType { get; set; } = "daily_average";
    public double AverageIntervalHours { get; set; } = 3;
    public double SpecificHour { get; set; } = 9;

    public bool FixSnowAccum { get; set; } = true;
    public bool RespectSnowAccum { get; set; } = true;

    public bool CheckRainHeight { get; set; } = true; 

    public override string ToString()
    {
        return $"FreezingTemperature = {FreezingTemperature}"
               + $", MeltingTemperature = {MeltingTemperature}"
               + $", MeasurementType = '{MeasurementType}'"
               + $", AverageIntervalHours = {AverageIntervalHours}"
               + $", SpecificHour = {SpecificHour}"
               + $", FixSnowAccum = {FixSnowAccum}"
               + $", RespectSnowAccum = {RespectSnowAccum}"
               + $", CheckRainHeight = {CheckRainHeight}";
    }

}
