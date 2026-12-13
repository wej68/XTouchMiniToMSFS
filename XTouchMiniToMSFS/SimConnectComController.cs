using Microsoft.FlightSimulator.SimConnect;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace XTouchMiniToMSFS
{
    /// <summary>
    ///  This class handles using COM_STBY_RADIO_SET_HZ to directly store the frequency. This means we need keep track of the frequency. So there's code to 
    ///  retreive the value when it changes in the sim, either from us or the user changing it via the controls in the sim. Further, to prevent a race 
    ///  condition, we need to make sure we throw out values read from the sim until we see the value we just sent it. That's to guard against someone spinning 
    ///  the knob faster than the sim can send the updated value back to us. The class also handles the case of the user manipulating the radio control in the
    ///  sim itself via the mouse.
    ///
    ///  This is a workaround for just using handling COM_RADIO_FRACT_INC and _DEC due to MSFS's quirks around 25kHz vs 8.33kHz. If you just send 
    ///  COM_RADIO_FRACT_INC and _DEC on a radio set to 8.33kHz spacing, it can end up hitting some illegal values, (in the real world, not all 
    ///  8.33 increments are supported/valid), and the sim gets confused.
    /// </summary>
    public class SimConnectComController : IDisposable
    {
        public static string[] SimConnectEvents = { "COM_STBY_RADIO_SET_HZ", "COM2_STBY_RADIO_SET_HZ", "COM1_RADIO_SWAP", "COM2_RADIO_SWAP" };
        public enum FrequencyRange
        {
            MHz,
            kHz
        }
        public class ComRadioFrequencyControl
        {
            public int RadioIndex { get; set; }
            public FrequencyRange FrequencyRange {  get; set; }
        }
        private readonly ILogger _logger;
        private enum DEFINITIONS { ComStateData = 9001 }
        private enum DATA_REQUESTS { ComStateRequest = 9001 }
        private enum GROUP { ComGroup = 9001 }

        private enum EVENTS
        {
            Com1StbySetHz = 9101,
            Com2StbySetHz = 9102,
            Com1Swap = 9103,
            Com2Swap = 9104
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)]
        private struct ComStateStruct
        {
            public double Com1ActiveHz;
            public double Com1StbyHz;
            public int Com1Spacing; // 0 = 25 kHz, 1 = 8.33 kHz
            public double Com2ActiveHz;
            public double Com2StbyHz;
            public int Com2Spacing; // 0 = 25 kHz, 1 = 8.33 kHz
        }

        private static readonly long FallbackTimeoutTicks = Stopwatch.Frequency * 3; // 3.0 seconds

        private class ComChannelState
        {
            public int ActiveHz;
            public int StandbyHz;
            public bool Is833Spacing;
            public int? PendingTargetHz;
            public long PendingSetTimestamp;
            public EVENTS SetHzEvent;
            public EVENTS SwapEvent;
        }

        private readonly SimConnect _simConnect;
        private readonly object _lock = new object();

        private readonly Dictionary<int, ComChannelState> _radios = new Dictionary<int, ComChannelState>();
        private bool _disposed;

        public SimConnectComController(SimConnect simConnect)
        {
            _logger = LoggingConfig.LoggerFactory.CreateLogger<SimConnectComController>();

            _simConnect = simConnect ?? throw new ArgumentNullException(nameof(simConnect));

            _radios[1] = new ComChannelState
            {
                StandbyHz = 118_000_000,
                ActiveHz = 118_000_000,
                Is833Spacing = true,
                SetHzEvent = EVENTS.Com1StbySetHz,
                SwapEvent = EVENTS.Com1Swap
            };

            _radios[2] = new ComChannelState
            {
                StandbyHz = 118_000_000,
                ActiveHz = 118_000_000,
                Is833Spacing = true,
                SetHzEvent = EVENTS.Com2StbySetHz,
                SwapEvent = EVENTS.Com2Swap
            };

            RegisterSimConnect();
        }

        private void RegisterSimConnect()
        {
            AddFloat64("COM ACTIVE FREQUENCY:1", "Hz");
            AddFloat64("COM STANDBY FREQUENCY:1", "Hz");
            AddInt32("COM SPACING MODE:1", "Enum");
            AddFloat64("COM ACTIVE FREQUENCY:2", "Hz");
            AddFloat64("COM STANDBY FREQUENCY:2", "Hz");
            AddInt32("COM SPACING MODE:2", "Enum");

            _simConnect.RegisterDataDefineStruct<ComStateStruct>(DEFINITIONS.ComStateData);
            _simConnect.OnRecvSimobjectData += OnRecvSimobjectData;

            _simConnect.RequestDataOnSimObject(
                DATA_REQUESTS.ComStateRequest,
                DEFINITIONS.ComStateData,
                SimConnect.SIMCONNECT_OBJECT_ID_USER,
                SIMCONNECT_PERIOD.SIM_FRAME,
                SIMCONNECT_DATA_REQUEST_FLAG.CHANGED,
                0, 0, 0);

            _simConnect.MapClientEventToSimEvent(EVENTS.Com1StbySetHz, "COM_STBY_RADIO_SET_HZ");
            _simConnect.MapClientEventToSimEvent(EVENTS.Com2StbySetHz, "COM2_STBY_RADIO_SET_HZ");
            _simConnect.MapClientEventToSimEvent(EVENTS.Com1Swap, "COM1_RADIO_SWAP");
            _simConnect.MapClientEventToSimEvent(EVENTS.Com2Swap, "COM2_RADIO_SWAP");
        }

        private void AddFloat64(string datumName, string units)
        {
            _simConnect.AddToDataDefinition(
                DEFINITIONS.ComStateData,
                datumName,
                units,
                SIMCONNECT_DATATYPE.FLOAT64,
                0.0f,
                SimConnect.SIMCONNECT_UNUSED);
        }

        private void AddInt32(string datumName, string units)
        {
            _simConnect.AddToDataDefinition(
                DEFINITIONS.ComStateData,
                datumName,
                units,
                SIMCONNECT_DATATYPE.INT32,
                0.0f,
                SimConnect.SIMCONNECT_UNUSED);
        }

        // =========================================================================
        // PUBLIC METHODS (radioIndex: 1 = COM1, 2 = COM2; direction: +1 or -1)
        // =========================================================================

        public void Step(ComRadioFrequencyControl comRadioControl, int direction)
        {
            switch (comRadioControl.FrequencyRange)
            {
                case FrequencyRange.MHz:
                    StepMHz(comRadioControl.RadioIndex, direction);
                    break;
                case FrequencyRange.kHz:
                    StepKHz(comRadioControl.RadioIndex, direction);
                    break;
            }
        }

        public void StepMHz(int radioIndex, int direction)
        {
            ComChannelState radio;
            if (!_radios.TryGetValue(radioIndex, out radio)) return;

            lock (_lock)
            {
                int mhz = radio.StandbyHz / 1_000_000;
                int khz = radio.StandbyHz % 1_000_000;

                mhz += direction;
                if (mhz > 136) mhz = 118;
                else if (mhz < 118) mhz = 136;

                CommitNewFrequency(radio, (mhz * 1_000_000) + khz);
            }
        }

        public void StepKHz(int radioIndex, int direction)
        {
            ComChannelState radio;
            if (!_radios.TryGetValue(radioIndex, out radio)) return;

            lock (_lock)
            {
                int mhzPart = (radio.StandbyHz / 1_000_000) * 1_000_000;
                int khzPart = radio.StandbyHz % 1_000_000;

                if (!radio.Is833Spacing)
                {
                    khzPart += direction * 25_000;
                    if (khzPart >= 1_000_000) khzPart = 0;
                    else if (khzPart < 0) khzPart = 975_000;
                }
                else
                {
                    int[] subOffsets = new int[] { 0, 5_000, 10_000, 15_000 };
                    int block25 = (khzPart / 25_000) * 25_000;
                    int remainder = khzPart % 25_000;

                    int idx = Array.IndexOf(subOffsets, remainder);
                    if (idx < 0) idx = 0;

                    idx += direction;
                    if (idx >= subOffsets.Length)
                    {
                        idx = 0;
                        block25 += 25_000;
                        if (block25 >= 1_000_000) block25 = 0;
                    }
                    else if (idx < 0)
                    {
                        idx = subOffsets.Length - 1;
                        block25 -= 25_000;
                        if (block25 < 0) block25 = 975_000;
                    }

                    khzPart = block25 + subOffsets[idx];
                }

                CommitNewFrequency(radio, mhzPart + khzPart);
            }
        }

        public void Swap(int radioIndex)
        {
            ComChannelState radio;
            if (!_radios.TryGetValue(radioIndex, out radio)) return;

            lock (_lock)
            {
                int previousActive = radio.ActiveHz;
                radio.ActiveHz = radio.StandbyHz;
                radio.StandbyHz = previousActive;

                radio.PendingTargetHz = radio.StandbyHz;
                radio.PendingSetTimestamp = Stopwatch.GetTimestamp();

                SendEvent(radio.SwapEvent, 0);
            }
        }

        private void CommitNewFrequency(ComChannelState radio, int newHz)
        {
            radio.StandbyHz = newHz;
            radio.PendingTargetHz = newHz;
            radio.PendingSetTimestamp = Stopwatch.GetTimestamp();

            SendEvent(radio.SetHzEvent, (uint)newHz);
        }

        private void SendEvent(EVENTS evt, uint data)
        {
            _simConnect.TransmitClientEvent(
                SimConnect.SIMCONNECT_OBJECT_ID_USER,
                evt,
                data,
                GROUP.ComGroup,
                SIMCONNECT_EVENT_FLAG.GROUPID_IS_PRIORITY);
        }

        private void OnRecvSimobjectData(SimConnect sender, SIMCONNECT_RECV_SIMOBJECT_DATA data)
        {
            if (data.dwRequestID != (uint)DATA_REQUESTS.ComStateRequest) return;

            var state = (ComStateStruct)data.dwData[0];

            lock (_lock)
            {
                ApplySimUpdate(_radios[1], state.Com1ActiveHz, state.Com1StbyHz, state.Com1Spacing == 1);
                ApplySimUpdate(_radios[2], state.Com2ActiveHz, state.Com2StbyHz, state.Com2Spacing == 1);
            }
            Com1Spacing = state.Com1Spacing == 1 ? "8.33kHz" : "25kHz";
            Com2Spacing = state.Com2Spacing == 1 ? "8.33kHz" : "25kHz";
        }

        public string Com1Spacing
        {
            get;
            set;
        }

        public string Com2Spacing
        {
            get;
            set;
        }

        private void ApplySimUpdate(ComChannelState radio, double rawActiveHz, double rawStbyHz, bool is833)
        {
            radio.Is833Spacing = is833;
            int simActiveHz = (int)(Math.Round(rawActiveHz / 5.0) * 5);
            int simStbyHz = (int)(Math.Round(rawStbyHz / 5.0) * 5);

            if (radio.PendingTargetHz.HasValue)
            {
                if (simStbyHz == radio.PendingTargetHz.Value)
                {
                    radio.PendingTargetHz = null;
                    radio.ActiveHz = simActiveHz;
                    radio.StandbyHz = simStbyHz;
                }
                else if (Stopwatch.GetTimestamp() - radio.PendingSetTimestamp > FallbackTimeoutTicks)
                {
                    radio.PendingTargetHz = null;
                    radio.ActiveHz = simActiveHz;
                    radio.StandbyHz = simStbyHz;
                }
                return;
            }

            radio.ActiveHz = simActiveHz;
            radio.StandbyHz = simStbyHz;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _simConnect.OnRecvSimobjectData -= OnRecvSimobjectData;
        }
    }

}
