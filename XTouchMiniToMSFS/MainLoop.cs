using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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
            //todo: what if there are more than one XTouch Mini? 
            var controller = await XTouchMiniStandardController.ConnectAsync(NullLogger.Instance, "X-TOUCH MINI");
            try
            {
                _logger.LogInformation("Connected to XTouch-mini");

                //todo: implement real handlers for these
                controller.ButtonUp += (sender, args) => _logger.LogTrace($"Button {args.Button} in {args.Layer} released");
                controller.KnobDown += (sender, args) => _logger.LogTrace($"Knob {args.Knob} in {args.Layer} pressed");
                controller.KnobUp += (sender, args) => _logger.LogTrace($"Knob {args.Knob} in {args.Layer} released");
                controller.FaderMoved += (sender, args) => _logger.LogTrace($"Fader {args.Layer} moved to position {args.Position}");

                _simConnectWrapper.Init();

                controller.KnobTurned += (sender, args) =>
                {
                    _logger.LogTrace($"Knob {args.Knob} in {args.Layer} turned to position {args.Value}");

                    //todo: this should be calculated in the XTouchMini library, not here.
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

        private const int CheckForSimConnectConnectionSeconds = 10;

        private async Task MainSimConnectLoop()
        {
            while (true)
            {
                await Task.Delay(CheckForSimConnectConnectionSeconds * 1000);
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
        }
    }
}
