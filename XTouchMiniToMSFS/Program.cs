using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.FlightSimulator.SimConnect;
using XTouchMiniToMSFS;
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using XTouchMini.Model;

class Program
{
    static async Task Main(string[] args)
    {
        LoggingConfig.ConfigureLogging(); // Configure logging once at startup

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
    }
}