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

            var isFirstLoop = true;
            var keepRunning = true;
            while (keepRunning)
            {
                int lineNumber = 2;
                Console.SetCursorPosition(0, lineNumber );
                Console.WriteLine($"MSFS Connection Status:    {(_simConnectWrapper.SimConnect == null ? "Not Connected": "Connected"), -99}   ");
                Console.SetCursorPosition(0, ++lineNumber);
                Console.WriteLine($"Aircraft Loaded in MSFS:   {_simConnectWrapper.LoadedAircraft, -99}");
                Console.SetCursorPosition(0, ++lineNumber);
                Console.WriteLine($"Current Mapping File:      {_simConnectWrapper.ConfigFile, -99}");
                Console.SetCursorPosition(0, ++lineNumber);
                Console.WriteLine($"Mappings Loaded At:        {(_simConnectWrapper.ConfigFileLastLoadedAt == DateTime.MinValue ? "" : _simConnectWrapper.ConfigFileLastLoadedAt.ToLongTimeString()), -99}");

                lineNumber++;
                Console.SetCursorPosition(0, ++lineNumber);
                Console.WriteLine("Hit 'R' key to reload mappings, <esc> to exit");
                Console.SetCursorPosition(0, ++lineNumber);
                Console.WriteLine("");
                Console.SetCursorPosition(0, ++lineNumber);
                Console.WriteLine("");

                string waitingToPollMSFSPrefix = $"Waiting to poll MSFS:  ";

                Console.SetCursorPosition(0, ++lineNumber);
                Console.Write(waitingToPollMSFSPrefix);

                int tickDisplayPosition = 0;

                using (CancellationTokenSource cts = new CancellationTokenSource())
                {
                    try
                    {
                        // Start a task to monitor for keystrokes
                        Task inputTask = Task.Run(() =>
                        {
                            while (keepRunning && !cts.Token.IsCancellationRequested)
                            {
                                if (tickDisplayPosition == 0)
                                {
                                    Console.SetCursorPosition(waitingToPollMSFSPrefix.Length, lineNumber);
                                    Console.Write($"{" ",-99}");
                                    Console.SetCursorPosition(waitingToPollMSFSPrefix.Length, lineNumber);
                                }

                                if (Console.KeyAvailable)
                                {
                                    var keyInfo = Console.ReadKey(intercept: true);

                                    if (_simConnectWrapper.SimConnect != null && keyInfo.Key == ConsoleKey.R)
                                        _simConnectWrapper.ReloadEventBindings();
                                    else if (keyInfo.Key == ConsoleKey.Escape)
                                    {
                                        keepRunning = false;
                                        cts.Cancel();
                                    }
                                }
                                else
                                {
                                    Thread.Sleep(1000);
                                    Console.SetCursorPosition(waitingToPollMSFSPrefix.Length + tickDisplayPosition++, lineNumber);
                                    Console.Write(".");
                                }
                            }
                        }, cts.Token);

                        if (!isFirstLoop)
                            await Task.Delay(SimConnectPollingSeconds * 1000, cts.Token);
                        isFirstLoop = false;

                        cts.Cancel();
                        await inputTask;

                        if (!keepRunning)
                        {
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

                        Console.SetCursorPosition(waitingToPollMSFSPrefix.Length, lineNumber);
                        Console.Write($"{"*polling*",-99}");
                        Thread.Sleep(1000);
                    }
                    catch (OperationCanceledException)
                    {
                        Console.WriteLine("");
                        Console.WriteLine("Exiting");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("");
                        Console.WriteLine($"An error occurred: {ex.Message}");
                    }
                }
            }
        }
    }
}
