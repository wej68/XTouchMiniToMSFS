using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;
using Serilog.Settings.AppSettings;


namespace XTouchMiniToMSFS
{
    public static class LoggingConfig
    {
        public static ILoggerFactory LoggerFactory { get; private set; }

        public static void ConfigureLogging()
        {
            Log.Logger = new LoggerConfiguration()
                .ReadFrom.AppSettings()
                .CreateLogger();
            //Log.Logger = new LoggerConfiguration()
            //    .MinimumLevel.Debug()
            //    .WriteTo.Debug()
            //    .WriteTo.File("XTouchMiniToMSFS-.log", rollingInterval: RollingInterval.Day)
            //    .CreateLogger();

            LoggerFactory = new SerilogLoggerFactory(Log.Logger); 
        }
    }

}
