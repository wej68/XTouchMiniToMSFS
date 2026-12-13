using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using XTouchMini.Model;
using System.Diagnostics;

namespace XTouchMiniToMSFS
{
    internal class MainLoop
    {
        private readonly ILogger _logger;
        private SimConnectWrapper _simConnectWrapper = new SimConnectWrapper();
        private readonly Channel<Action> _simConnectQueue = 
            Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });


        public MainLoop()
        {
            _logger = LoggingConfig.LoggerFactory.CreateLogger<MainLoop>();
        }

        public async Task Run()
        {
            // Raise process priority so MSFS cannot starve the WinMM MIDI callback thread
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High;

            _logger.LogTrace("Starting MainLoop...");
            //todo: Add support for more than one XTouch Mini
            var controller = await XTouchMiniStandardController.ConnectAsync(NullLogger.Instance, "X-TOUCH MINI");

            using (var workerCts = new CancellationTokenSource())
            {
                // Single dedicated worker thread for all SimConnect calls and logging
                var workerTask = Task.Factory.StartNew(async () =>
                {
                    Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;

                    try
                    {
                        while (await _simConnectQueue.Reader.WaitToReadAsync(workerCts.Token))
                        {
                            Action work;
                            while (_simConnectQueue.Reader.TryRead(out work))
                            {
                                try
                                {
                                    work();
                                }
                                catch (Exception ex)
                                {
                                    _logger.LogError(ex, "Exception executing queued SimConnect action");
                                }
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        // Expected during shutdown
                    }
                }, workerCts.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

                try
                {
                    _logger.LogInformation("Connected to XTouch-mini");

                    // Initialize SimConnect on the same single worker thread
                    _simConnectQueue.Writer.TryWrite(() => _simConnectWrapper.Init());

                    // TODO: Implement real handlers for ButtonUp / KnobUp if needed
                    controller.ButtonUp += (sender, args) =>
                    {
                        var button = args.Button;
                        var layer = args.Layer;
                        _simConnectQueue.Writer.TryWrite(() =>
                            _logger.LogTrace("Button {Button} in {Layer} released", button, layer));
                    };

                    controller.KnobUp += (sender, args) =>
                    {
                        var knob = args.Knob;
                        var layer = args.Layer;
                        _simConnectQueue.Writer.TryWrite(() =>
                            _logger.LogTrace("Knob {Knob} in {Layer} released", knob, layer));
                    };

                    controller.KnobTurned += (sender, args) =>
                    {
                        var layer = args.Layer.ToString();
                        var knob = args.Knob;
                        var value = args.Value;
                        // this should be calculated in the XTouchMini library, not here.
                        var isPositive = value > 64;

                        ///////////////////////////////////////
                        // The Xtouch mini sends information on how fast the knob is changing. slow increase is 65, slightly faster is 66, and so on. Same
                        // for decreasing. Slow is 63, slightly faster is 62 etc. A simple way to handle this is to pass in the magnitude to KnobChange.
                        // So 65 = 1, 66 = 2, etc. and in KnobChange, issue one simconnect event for each.
                        //var magnitude = Math.Abs(args.Value - 64); // 64 is the neutral position, so we take the absolute difference from it

                        // Disable magnitude for now. Doesn't feel right for things I've tried so far. I.e., frequency changes, heading bug
                        // If it does prove useful for something, need to make it configurable per knob assignment.

                        //_simConnectWrapper.KnobChange(knobIndex, isPositive, magnitude);
                        ///////////////////////////////////////


                        _simConnectQueue.Writer.TryWrite(() =>
                        {
                            _logger.LogTrace("Knob {Knob} in {Layer} turned to position {Value}", knob, layer, value);
                            _simConnectWrapper.KnobChange(layer, knob, isPositive, magnitude: 1);
                        });
                    };

                    controller.ButtonDown += (sender, args) =>
                    {
                        var layer = args.Layer.ToString();
                        var button = args.Button;

                        _simConnectQueue.Writer.TryWrite(() =>
                        {
                            _logger.LogTrace("Button {Button} in {Layer} pressed", button, layer);
                            _simConnectWrapper.ButtonDown(layer, button);
                        });
                    };

                    controller.KnobDown += (sender, args) =>
                    {
                        var layer = args.Layer.ToString();
                        var knob = args.Knob;

                        _simConnectQueue.Writer.TryWrite(() =>
                        {
                            _logger.LogTrace("Knob {Knob} in {Layer} pressed", knob, layer);
                            _simConnectWrapper.KnobButtonDown(layer, knob);
                        });
                    };

                    controller.FaderMoved += (sender, args) =>
                    {
                        var layer = args.Layer.ToString();
                        var position = args.Position;

                        _simConnectQueue.Writer.TryWrite(() =>
                        {
                            _logger.LogTrace("Fader {Layer} moved to position {Position}", layer, position);
                            _simConnectWrapper.FaderMoved(layer, position);
                        });
                    };

                    await MainSimConnectLoop();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Exception in MainLoop");
                }
                finally
                {
                    _simConnectQueue.Writer.TryComplete();
                    workerCts.Cancel();

                    try
                    {
                        await workerTask;
                    }
                    catch (OperationCanceledException)
                    {
                        // Expected during shutdown
                    }

                    if (controller != null)
                    {
                        await controller.DisposeAsync();
                    }
                }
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
                Console.SetCursorPosition(0, ++lineNumber);
                Console.WriteLine($"COM1 Spacing:              {(_simConnectWrapper.Com1Spacing()), -99}");
                Console.SetCursorPosition(0, ++lineNumber);
                Console.WriteLine($"COM2 Spacing:              {(_simConnectWrapper.Com2Spacing()), -99}");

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
                                        _simConnectQueue.Writer.TryWrite(() => _simConnectWrapper.ReloadEventBindings());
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
                            _simConnectQueue.Writer.TryWrite(() => _simConnectWrapper.CheckForEvents());
                        }

                        Console.SetCursorPosition(waitingToPollMSFSPrefix.Length, lineNumber);
                        Console.Write($"{"*polling*",-99}");
                        Thread.Sleep(1000);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("");
                        Console.WriteLine($"An error occurred: {ex.Message}");
                    }
                }
            }
            Console.WriteLine("");
            Console.WriteLine("Exiting");
        }
    }
}
