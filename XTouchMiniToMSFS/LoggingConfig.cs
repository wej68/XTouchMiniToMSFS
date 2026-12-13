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
            var logPath = System.Configuration.ConfigurationManager.AppSettings["serilog:write-to:File.path"]
                  ?? @"C:\Logs\XTouchMiniToMSFS-.log";

            Log.Logger = new LoggerConfiguration()
                .ReadFrom.AppSettings()
                .WriteTo.Async(a => a.File(
                    path: logPath,
                    rollingInterval: RollingInterval.Day,
                    outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz}] [{Level:u3}] {Message:lj}{NewLine}{Exception}"))
                .CreateLogger();

            LoggerFactory = new SerilogLoggerFactory(Log.Logger); 
        }
    }

}
