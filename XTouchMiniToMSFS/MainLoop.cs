using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using XTouchMini.Model;

namespace XTouchMiniToMSFS
{
    internal class MainLoop
    {
        private readonly ILogger _logger;
        private SimConnectWrapper _simConnectWrapper = new SimConnectWrapper();

        public MainLoop()
        {
            _logger = LoggingConfig.LoggerFactory.CreateLogger<MainLoop>();
        }

        public async Task Run()
        {
            _logger.LogTrace("Starting MainLoop...");
            //todo: Add support for more than one XTouch Mini
            var controller = await XTouchMiniStandardController.ConnectAsync(NullLogger.Instance, "X-TOUCH MINI");
            try
            {
                _logger.LogInformation("Connected to XTouch-mini");

                //todo: implement real handlers for these
                controller.ButtonUp += (sender, args) => _logger.LogTrace($"Button {args.Button} in {args.Layer} released");
                controller.KnobUp += (sender, args) => _logger.LogTrace($"Knob {args.Knob} in {args.Layer} released");

                _simConnectWrapper.Init();

                controller.KnobTurned += (sender, args) =>
                {
                    _logger.LogTrace($"Knob {args.Knob} in {args.Layer} turned to position {args.Value}");

                    // this should be calculated in the XTouchMini library, not here.
                    var isPositive = args.Value > 64 ? true : false;

                    ///////////////////////////////////////
                    // The Xtouch mini sends information on how fast the knob is changing. slow increase is 65, slightly faster is 66, and so on. Same
                    // for decreasing. Slow is 63, slightly faster is 62 etc. A simple way to handle this is to pass in the magnitude to KnobChange.
                    // So 65 = 1, 66 = 2, etc. and in KnobChange, issue one simconnect event for each.
                    //var magnitude = Math.Abs(args.Value - 64); // 64 is the neutral position, so we take the absolute difference from it

                    // Disable magnitude for now. Doesn't feel right for things I've tried so far. I.e., frequency changes, heading bug
                    // If it does prove useful for something, need to make it configurable per knob assignment.

                    //_simConnectWrapper.KnobChange(knobIndex, isPositive, magnitude);
                    ///////////////////////////////////////

                    _simConnectWrapper.KnobChange(args.Layer.ToString(), args.Knob, isPositive, magnitude: 1); 
                };

                controller.ButtonDown += (sender, args) =>
                {
                    _logger.LogTrace($"Button {args.Button} in {args.Layer} pressed");
                    _simConnectWrapper.ButtonDown(args.Layer.ToString(), args.Button);
                };

                controller.KnobDown += (sender, args) =>
                {
                    _logger.LogTrace($"Knob {args.Knob} in {args.Layer} pressed");
                    _simConnectWrapper.KnobButtonDown(args.Layer.ToString(), args.Knob);
                };

                controller.FaderMoved += (sender, args) =>
                {
                    _logger.LogTrace($"Fader {args.Layer} moved to position {args.Position}");
                    _simConnectWrapper.FaderMoved(args.Layer.ToString(), args.Position);
                };

                await MainSimConnectLoop();
            }
            catch(Exception ex)
            {
                _logger.LogError($"Exception in MainLoop: {ex.Message}: {ex.StackTrace}");
            }
            finally
            {
                await controller.DisposeAsync();
            }
        }

        private const int SimConnectPollingSeconds = 10;

        private async Task MainSimConnectLoop()
        {
            Console.Clear();


            Console.SetCursorPosition(0, 0);
            Console.WriteLine("--- XTouchMiniToMSFS ---");
            Console.SetCursorPosition(0, 2);
            Console.WriteLine($" (note there's a {SimConnectPollingSeconds} second lag) ");

            var keepRunning = true;
            while (keepRunning)
            {
                int lineNumber = 4;
                Console.SetCursorPosition(0, lineNumber );
                Console.WriteLine($"MSFS Connection Status:    {(_simConnectWrapper.SimConnect == null ? "Not Connected": "Connected"), -99}   ");
                Console.SetCursorPosition(0, ++lineNumber);
                Console.WriteLine($"Aircraft Loaded in MSFS:   {_simConnectWrapper.LoadedAircraft, -99}");
                Console.SetCursorPosition(0, ++lineNumber);
                Console.WriteLine($"Current Mapping File:      {_simConnectWrapper.ConfigFile, -99}");

                lineNumber++;
                Console.SetCursorPosition(0, ++lineNumber);
                Console.WriteLine("Hit any key to exit");
                Console.SetCursorPosition(0, ++lineNumber);
                Console.WriteLine("");

                using (CancellationTokenSource cts = new CancellationTokenSource())
                {
                    try
                    {
                        // Start a task to monitor for keystrokes
                        Task inputTask = Task.Run(() =>
                        {
                            while (keepRunning)
                            {
                                if (Console.KeyAvailable)
                                {
                                    keepRunning = false;
                                    cts.Cancel();
                                }
                                else
                                    Thread.Sleep(1000);
                            }
                        });

                        await Task.Delay(SimConnectPollingSeconds * 1000, cts.Token);

                        if (!keepRunning)
                        {
                            // If we were cancelled, exit the loop
                            break;
                        }

                        if (_simConnectWrapper.SimConnect == null)
                        {
                            _logger.LogInformation("Attempting to connect to MSFS");
                            _simConnectWrapper.Init();
                        }
                        else
                        {
                            _simConnectWrapper.CheckForEvents();
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        Console.WriteLine("Exiting");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"An error occurred: {ex.Message}");
                    }
                }
            }
        }
    }
}
