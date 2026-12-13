using Microsoft.Extensions.Logging;
using Serilog;
using System;
using System.Threading.Tasks;
using XTouchMiniToMSFS;

class Program
{
    static async Task Main(string[] args)
    {
        ConsoleIconHelper.Initialize();
        Console.Title = "XTouchMiniToMSFS";

        LoggingConfig.ConfigureLogging();

        var logger = LoggingConfig.LoggerFactory.CreateLogger("XTouchMiniToMSFS");

        try
        {
            logger.LogInformation("Application starting up");
            var mainLoop = new MainLoop();
            await mainLoop.Run();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Application terminated unexpectedly");
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

}