using Microsoft.Extensions.Logging;
using Microsoft.FlightSimulator.SimConnect;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;

namespace XTouchMiniToMSFS
{
    internal class SimConnectWrapper
    {
        private readonly ILogger _logger;
        public SimConnect SimConnect { get; private set; }
        private const int WM_USER_SIMCONNECT = 0x402;

        private SimConnectComController _simConnectComController;

        public SimConnectWrapper()
        {
            _logger = LoggingConfig.LoggerFactory.CreateLogger<SimConnectWrapper>();
        }

        private bool _initializedAtLeastOnce = false;
        public void Init()
        {
            try
            {
                SimConnect = new SimConnect("XTouchMiniToMSFS", (IntPtr)0, WM_USER_SIMCONNECT, null, 0);

                SimConnect.OnRecvOpen += new SimConnect.RecvOpenEventHandler(simconnect_OnRecvOpen);
                SimConnect.OnRecvQuit += new SimConnect.RecvQuitEventHandler(simconnect_OnRecvQuit);
                SimConnect.OnRecvException += new SimConnect.RecvExceptionEventHandler(simconnect_OnRecvException);

                //////////////////////////////////
                // get the currently loaded aircraft and load the event bindings for it
                if (!_initializedAtLeastOnce)
                {
                    SimConnect.OnRecvSystemState += new SimConnect.RecvSystemStateEventHandler(simconnect_OnRecvSystemState);
                    SimConnect.RequestSystemState(SystemStateRequests.AircraftLoaded, "AircraftLoaded");
                }

                // load event bindings whenever an aircraft is loaded in MSFS. Note this depends on SimConnect.ReceiveMessage being called periodically
                SimConnect.OnRecvEventFilename += new SimConnect.RecvEventFilenameEventHandler(simconnect_OnRecvEventFilename);
                SimConnect.SubscribeToSystemEvent(SystemEvents.AircraftLoaded, "AircraftLoaded");
                //////////////////////////////////

                SimConnect.OnRecvSimobjectDataBytype += new SimConnect.RecvSimobjectDataBytypeEventHandler(simconnect_OnRecvSimobjectDataBytype);

                _initializedAtLeastOnce = true;
            }
            catch (COMException)
            {
                _logger.LogInformation("Failed to connect to MSFS");
                CloseConnection();
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Exception connecting to MSFS");
                CloseConnection();
            }
        }

        public void CheckForEvents()
        {
            try
            {
                SimConnect.ReceiveMessage();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception while receiving SimConnect messages");
                CloseConnection();
            }
        }

        private Dictionary<Enum, uint> _simConnectEventUIntDataParametersByEventEnum = new Dictionary<Enum, uint>();
        private Dictionary<Enum, string> _simConnectEventToggleSimVarDatumNamesByEventEnum = new Dictionary<Enum, string>();
        private Dictionary<Enum, Tuple<short, short>> _simConnectEventMinMaxTogglesByEventEnum = new Dictionary<Enum, Tuple<short, short>>();
        private Dictionary<Enum, SimConnectComController.ComRadioFrequencyControl> _simConnectEventComRadioFrequencyControlsByEventEnum = new Dictionary<Enum, SimConnectComController.ComRadioFrequencyControl>();
        private Dictionary<Enum, int> _simConnectEventComRadioSwapControlsByEventEnum = new Dictionary<Enum, int>();


        // Define a DTO for deserialization
        [DataContract]
        class EventBinding
        {
            [DataMember]
            public bool Ignore { get; set; } = false;
            [DataMember]
            public string XTouchMiniEvent { get; set; }
            [DataMember]
            public string SimConnectEvent { get; set; }
            [DataMember]
            public string Parameter { get; set; }

            /// <summary>
            ///  This isn't used for anything and is completely ignored. 
            /// </summary>
            [DataMember]
            public string Documentation { get; set; }
        }

        private const string _aircraftNotYetLoaded = "<Aircraft not loaded yet>";
        public string ConfigFile { get; private set; } = _aircraftNotYetLoaded;
        public DateTime ConfigFileLastLoadedAt { get; private set; } = DateTime.MinValue;
        public string LoadedAircraft { get; private set; } = _aircraftNotYetLoaded;

        private void ClearEventBindings()
        {
            _simConnectEventUIntDataParametersByEventEnum.Clear();
            _simConnectEventToggleSimVarDatumNamesByEventEnum.Clear();
            _simConnectEventMinMaxTogglesByEventEnum.Clear();
            _simConnectEventComRadioFrequencyControlsByEventEnum.Clear();
            _simConnectEventComRadioSwapControlsByEventEnum.Clear();
            if (_simConnectComController != null) _simConnectComController.Dispose();

            // reinitialize SimConnect to clear any previous bindings
            ResetConnection();
            Init(); 
        }

        public void ReloadEventBindings()
        {
            if (LoadedAircraft.Equals(_aircraftNotYetLoaded))
                return;
            LoadEventBindings(LoadedAircraft + ".json");
        }

        private void LoadEventBindings(string aircraftSpecificConfigFile)
        {
            ClearEventBindings();
            ConfigFileLastLoadedAt = DateTime.MinValue;

            string configFile = aircraftSpecificConfigFile;

            if (!File.Exists(configFile))
            {
                // aircraft specific config file not found, try the default one
                _logger.LogInformation("Aircaft specific config file {ConfigFile} not found. Try to use {UserSuppliedFile}", configFile, _userSuppliedDefaultBindingsFile);
                if (File.Exists(_userSuppliedDefaultBindingsFile))
                {
                    configFile = _userSuppliedDefaultBindingsFile;
                }
                else
                {
                    _logger.LogInformation("{UserSuppliedDefaultConfigFile} not found: Try to use {DistributedConfigFile} from install folder",
                        _userSuppliedDefaultBindingsFile, _distributedBindingsFile);
                    string distributedBindingsFileFullPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, _distributedBindingsFile);

                    if (File.Exists(distributedBindingsFileFullPath))
                    { 
                        configFile = distributedBindingsFileFullPath;
                    }
                    else
                    {
                        _logger.LogError("Bindings file from install folder not found: {DistributedBindingsFile}. Cannot proceed without a valid config file.",
                            distributedBindingsFileFullPath);
                        ConfigFile = $"Default config file not found: {_distributedBindingsFile} in install folder. No mappings loaded.";
                        return;
                    }
                }
            }

            _logger.LogInformation("Loading event bindings from config file: " + configFile);

            ConfigFile = configFile;

            List<EventBinding> bindings;
            try
            {
                using (var stream = File.OpenRead(configFile))
                {
                    var serializer = new DataContractJsonSerializer(typeof(List<EventBinding>));
                    bindings = (List<EventBinding>) serializer.ReadObject(stream);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading {configFile}", configFile);
                return;
            }

            bool containsComRadioSetMhzControl = false;
            foreach (var binding in bindings)
            {
                if (binding.Ignore) continue;

                if (string.IsNullOrEmpty(binding.XTouchMiniEvent) || string.IsNullOrEmpty(binding.SimConnectEvent))
                {
                    _logger.LogError("Invalid binding entry in config: {XTouchMiniEvent} / {SimConnectEvent}", binding.XTouchMiniEvent, binding.SimConnectEvent);
                    continue;
                }

                EventsEnum eventsEnumItem;
                if (!Enum.TryParse<EventsEnum>(binding.XTouchMiniEvent, out eventsEnumItem))
                {
                    _logger.LogError("Unknown event binding: {XTouchMiniEvent}. Ignoring", binding.XTouchMiniEvent);
                    continue;
                }

                var strSimConnectEvent = binding.SimConnectEvent;
                uint simConnectEventDataUIntValue = 0;

                if (SimConnectComController.SimConnectEvents.Contains(binding.SimConnectEvent))
                    containsComRadioSetMhzControl = true;

                if (!string.IsNullOrEmpty(binding.Parameter))
                {
                    if (binding.Parameter.StartsWith("TOGGLE="))
                    {
                        var simVarDatumName = binding.Parameter.Substring("TOGGLE=".Length).Trim();
                        _simConnectEventToggleSimVarDatumNamesByEventEnum.Add(eventsEnumItem, simVarDatumName);
                        _logger.LogTrace("Mapping event {eventsEnumItem} to SimConnect event {strSimConnectEvent} as a TOGGLE with SimVar {simVarDatumName}",
                            eventsEnumItem, strSimConnectEvent, simVarDatumName);
                    }
                    else if (binding.Parameter.StartsWith("MIN_MAX_TOGGLE="))
                    {
                        var strMinMaxClause = binding.Parameter.Substring("MIN_MAX_TOGGLE=".Length).Trim();
                        var minMaxTokens = strMinMaxClause.Split(',');
                        if (minMaxTokens.Length != 2)
                        {
                            _logger.LogError("MIN_MAX_TOGGLE requires 2 integer values separated by a comma: {XTouchMiniEvent}. Ignoring", binding.XTouchMiniEvent);
                            continue;
                        }
                        short minValue;
                        if (!Int16.TryParse(minMaxTokens[0], out minValue))
                        {
                            _logger.LogError("Couldn't parse first value in MIN_MAX_TOGGLE: {XTouchMiniEvent}. Ignoring", binding.XTouchMiniEvent);
                            continue;
                        }
                        short maxValue;
                        if (!Int16.TryParse(minMaxTokens[1], out maxValue))
                        {
                            _logger.LogError("Couldn't parse 2nd value in MIN_MAX_TOGGLE: {XTouchMiniEvent}. Ignoring", binding.XTouchMiniEvent);
                            continue;
                        }
                        _simConnectEventMinMaxTogglesByEventEnum.Add(eventsEnumItem, new Tuple<short, short>(minValue, maxValue));
                        _logger.LogTrace("Mapping event {eventsEnumItem} to SimConnect event {strSimConnectEvent} as a MIN_MAX_TOGGLE with min {minValue} and max {maxValue}",
                            eventsEnumItem, strSimConnectEvent, minValue, maxValue);
                    }
                    else if (binding.Parameter.StartsWith("FrequencyRange="))
                    {
                        // Note these COM*_STBY_RADIO_SET_HZ call MapClientEventToSimEvent in SimConnectComController
                        if (binding.SimConnectEvent.StartsWith("COM") && binding.SimConnectEvent.EndsWith("_STBY_RADIO_SET_HZ"))
                        {
                            var strFrequencyRange = binding.Parameter.Substring("FrequencyRange=".Length).Trim();
                            SimConnectComController.FrequencyRange frequencyRange;
                            if (!Enum.TryParse<SimConnectComController.FrequencyRange>(strFrequencyRange, out frequencyRange))
                            {
                                _logger.LogError("Unknown FrequencyRange value {frequencyRange}, {SimConnectEvent}. Ignoring", 
                                    strFrequencyRange, strSimConnectEvent);
                                continue;
                            }
                            int radioIndex;
                            switch (binding.SimConnectEvent)
                            {
                                case "COM_STBY_RADIO_SET_HZ":
                                    radioIndex = 1;
                                    break;
                                case "COM2_STBY_RADIO_SET_HZ":
                                    radioIndex = 2;
                                    break;
                                default:
                                    _logger.LogError("Unknown COM*_STBY_RADIO_SET_HZ value {SimConnectEvent}. Ignoring", strSimConnectEvent);
                                    continue;
                            }
                            _simConnectEventComRadioFrequencyControlsByEventEnum.Add(
                                eventsEnumItem, new SimConnectComController.ComRadioFrequencyControl { FrequencyRange = frequencyRange, RadioIndex = radioIndex });
                            _logger.LogTrace("Mapping event {eventsEnumItem} to SimConnect event {strSimConnectEvent} for {RadioIndex} and {FrequencyRange}",
                                eventsEnumItem, strSimConnectEvent, radioIndex, strFrequencyRange);
                        }
                        continue;
                    }
                    else if (UInt32.TryParse(binding.Parameter, out simConnectEventDataUIntValue))
                    {
                        _simConnectEventUIntDataParametersByEventEnum.Add(eventsEnumItem, simConnectEventDataUIntValue);
                        _logger.LogTrace("Mapping event {eventsEnumItem} to SimConnect event {strSimConnectEvent} and value {simConnectEventDataUIntValue}",
                            eventsEnumItem, strSimConnectEvent, simConnectEventDataUIntValue);
                    }
                    else
                    {
                        _logger.LogError("Error converting data value to uint for event binding {XTouchMiniEvent}: {Parameter}. Ignoring",
                            binding.XTouchMiniEvent, binding.Parameter);
                        continue;
                    }
                }
                else
                {
                    _logger.LogTrace("Mapping event {eventsEnumItem} to SimConnect event {strSimConnectEvent}",
                        eventsEnumItem, strSimConnectEvent);

                    // note these COM*_RADIO_SWAPs call MapClientEventToSimEvent in SimConnectComController
                    if (strSimConnectEvent.Equals("COM1_RADIO_SWAP"))
                    {
                        _simConnectEventComRadioSwapControlsByEventEnum.Add(eventsEnumItem, 1);
                        continue;
                    }
                    else if (strSimConnectEvent.Equals("COM2_RADIO_SWAP"))
                    {
                        _simConnectEventComRadioSwapControlsByEventEnum.Add(eventsEnumItem, 2);
                        continue;
                    }
                }

                SimConnect.MapClientEventToSimEvent(eventsEnumItem, strSimConnectEvent);
            }
            if (containsComRadioSetMhzControl)
                _simConnectComController = new SimConnectComController(SimConnect);
            ConfigFileLastLoadedAt = DateTime.Now;
        }


        private void simconnect_OnRecvException(SimConnect sender, SIMCONNECT_RECV_EXCEPTION data)
        {
            string description = GetSimConnectExceptionDescription(data.dwException);
            //todo: use message template
            _logger.LogError(
                $"SimConnect Exception received: " +
                $"Exception={data.dwException} (0x{data.dwException:X}) - {description}, " +
                $"SendID={data.dwSendID}, " +
                $"Index={data.dwIndex}"
            );
        }

        private void simconnect_OnRecvOpen(SimConnect sender, SIMCONNECT_RECV_OPEN data)
        {
            _logger.LogTrace("Connected to MSFS");
        }

        private void simconnect_OnRecvQuit(SimConnect sender, SIMCONNECT_RECV data)
        {
            _logger.LogTrace("MSFS has exited");
            CloseConnection();
        }

        public void End()
        {
            _logger.LogTrace("Ending MSFS session");
            CloseConnection();
        }

        private void ResetConnection()
        {
            try
            {
                SimConnect.UnsubscribeFromSystemEvent(SystemEvents.AircraftLoaded);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Exception unsubscribing from system event");
            }
            CloseConnection();
        }

        private void CloseConnection()
        {
            if (SimConnect != null)
            {
                System.Threading.Thread.Sleep(500); 
                SimConnect.Dispose();
                SimConnect = null;
                System.Threading.Thread.Sleep(500); 
            }
        }

        private void simconnect_OnRecvSimobjectDataBytype(SimConnect sender, SIMCONNECT_RECV_SIMOBJECT_DATA_BYTYPE data)
        {
            _waitingForData = false;
            if (data.dwRequestID == (uint)DataRequests.BoolRequest)
            {
                var boolStruct = (BoolStruct)data.dwData[0];
                _retreivedBoolValue = boolStruct.value;
            }
            else
            {
                _logger.LogError("Unknown request ID from MSFS: {requestID}", (uint)data.dwRequestID);
            }
        }

        private const string _userSuppliedDefaultBindingsFile = "default.json"; 
        private const string _distributedBindingsFile = "XTouchMiniToMSFS.json"; 


        private void LoadEventBindingsForAircraft(string loadedAircraftPath)
        {
            const string prefix = "simobjects\\airplanes\\";
            const string suffix = "\\aircraft.cfg";
            
            string loadedAircraftFullPathLower = loadedAircraftPath.ToLowerInvariant();
            int prefixIndex = loadedAircraftFullPathLower.IndexOf(prefix);
            int suffixIndex = loadedAircraftFullPathLower.LastIndexOf(suffix);
            var configFile = "";

            if (prefixIndex >= 0 && suffixIndex > prefixIndex)
            {
                int start = prefixIndex + prefix.Length;
                int length = suffixIndex - start;
                LoadedAircraft = loadedAircraftPath.Substring(start, length);
                configFile = $"{LoadedAircraft}.json";
            }
            else if (string.IsNullOrEmpty(loadedAircraftPath) || loadedAircraftPath.Equals("."))
            {
                _logger.LogInformation("LoadedAircraft path not yet set from MSFS: {loadedAircraftPath}", loadedAircraftPath);
                LoadedAircraft = _aircraftNotYetLoaded;
                configFile = $"{_distributedBindingsFile}";
            }
            else
            {
                _logger.LogWarning("Unexpected LoadedAircraft path format from MSFS: {loadedAircraftPath}", loadedAircraftPath); 
                LoadedAircraft = "Error parsing aircraft path from MSFS";
                configFile = $"{_distributedBindingsFile}";
            }

            LoadEventBindings(configFile);
        }

        private void simconnect_OnRecvSystemState(SimConnect sender, SIMCONNECT_RECV_SYSTEM_STATE data)
        {
            if (data.dwRequestID == (uint)SystemStateRequests.AircraftLoaded)
            {
                // loadedAircraftPath will be something like "SimObjects\Airplanes\Carenado_C182RG\aircraft.CFG"
                var loadedAircraftPath = (string)data.szString;
                _logger.LogInformation("New aircraft loaded: {loadedAircraftPath}", loadedAircraftPath);

                LoadEventBindingsForAircraft(loadedAircraftPath);
            }
            else
            {
                _logger.LogError("Unhandled request ID from MSFS: {requestID}. Ignoring", (uint)data.dwRequestID);
            }
        }


        private void simconnect_OnRecvEventFilename(SimConnect sender, SIMCONNECT_RECV_EVENT_FILENAME data)
        {
            if (data.uEventID == (uint)SystemEvents.AircraftLoaded)
            {
                // loadedAircraftPath will be something like "c:\users\myusername\appdata\local\packages\microsoft.flightsimulator_8wekyb3d8bbwe\localcache\packages\official\onestore\asobo-aircraft-c172sp-as1000\simobjects\airplanes\asobo_c172sp_as1000\aircraft.cfg"
                string loadedAircraftPath = data.szFileName;
                _logger.LogInformation("New aircraft loaded: {loadedAircraftPath}", loadedAircraftPath);

                LoadEventBindingsForAircraft(loadedAircraftPath);
            }
            else
            {
                _logger.LogError("Unhandled event ID from MSFS: {eventID}. Ignoring", (uint)data.uEventID);
            }
        }


        private bool _waitingForData = false;


        /// <summary>
        /// 
        /// </summary>
        /// <param name="knobIndex"></param>
        /// <param name="isPositive"></param>
        /// <param name="magnitude"></param>
        public void KnobChange(string strLayer, int knobIndex, bool isPositive, int magnitude)
        {
            if (SimConnect == null)
                return;

            if (strLayer != "LayerA" && strLayer != "LayerB")
            {
                _logger.LogError("Invalid layer: {Layer} when processing knob change. Expected 'LayerA' or 'LayerB'.", strLayer);
                return;
            }
            EventsEnum eventsEnumItem = EventsEnum.NotSet;
            switch (knobIndex)
            {
                case 1:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = isPositive ? EventsEnum.Knob1LayerAIncrease : EventsEnum.Knob1LayerADecrease;
                            break;
                        case "LayerB":
                            eventsEnumItem = isPositive ? EventsEnum.Knob1LayerBIncrease : EventsEnum.Knob1LayerBDecrease;
                            break;
                    }
                    break;
                case 2:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = isPositive ? EventsEnum.Knob2LayerAIncrease : EventsEnum.Knob2LayerADecrease;
                            break;
                        case "LayerB":
                            eventsEnumItem = isPositive ? EventsEnum.Knob2LayerBIncrease : EventsEnum.Knob2LayerBDecrease;
                            break;
                    }
                    break;
                case 3:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = isPositive ? EventsEnum.Knob3LayerAIncrease : EventsEnum.Knob3LayerADecrease;
                            break;
                        case "LayerB":
                            eventsEnumItem = isPositive ? EventsEnum.Knob3LayerBIncrease : EventsEnum.Knob3LayerBDecrease;
                            break;
                    }
                    break;
                case 4:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = isPositive ? EventsEnum.Knob4LayerAIncrease : EventsEnum.Knob4LayerADecrease;
                            break;
                        case "LayerB":
                            eventsEnumItem = isPositive ? EventsEnum.Knob4LayerBIncrease : EventsEnum.Knob4LayerBDecrease;
                            break;
                    }
                    break;
                case 5:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = isPositive ? EventsEnum.Knob5LayerAIncrease : EventsEnum.Knob5LayerADecrease;
                            break;
                        case "LayerB":
                            eventsEnumItem = isPositive ? EventsEnum.Knob5LayerBIncrease : EventsEnum.Knob5LayerBDecrease;
                            break;
                    }
                    break;
                case 6:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = isPositive ? EventsEnum.Knob6LayerAIncrease : EventsEnum.Knob6LayerADecrease;
                            break;
                        case "LayerB":
                            eventsEnumItem = isPositive ? EventsEnum.Knob6LayerBIncrease : EventsEnum.Knob6LayerBDecrease;
                            break;
                    }
                    break;
                case 7:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = isPositive ? EventsEnum.Knob7LayerAIncrease : EventsEnum.Knob7LayerADecrease;
                            break;
                        case "LayerB":
                            eventsEnumItem = isPositive ? EventsEnum.Knob7LayerBIncrease : EventsEnum.Knob7LayerBDecrease;
                            break;
                    }
                    break;
                case 8:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = isPositive ? EventsEnum.Knob8LayerAIncrease : EventsEnum.Knob8LayerADecrease;
                            break;
                        case "LayerB":
                            eventsEnumItem = isPositive ? EventsEnum.Knob8LayerBIncrease : EventsEnum.Knob8LayerBDecrease;
                            break;
                    }
                    break;
                default:
                    _logger.LogError("Invalid knob index: {knobIndex}.", knobIndex);
                    return;
            }
            if (_simConnectEventComRadioFrequencyControlsByEventEnum.ContainsKey(eventsEnumItem))
            {
                _simConnectComController.Step(_simConnectEventComRadioFrequencyControlsByEventEnum[eventsEnumItem], isPositive ? 1 : -1 );
                return;
            }
            uint param = 0;
            if (_simConnectEventUIntDataParametersByEventEnum.ContainsKey(eventsEnumItem))
                param = _simConnectEventUIntDataParametersByEventEnum[eventsEnumItem];

            for (int i = 0; i < magnitude; i++)
                SimConnect.TransmitClientEvent(SimConnect.SIMCONNECT_OBJECT_ID_USER, eventsEnumItem, param, NOTIFICATION_GROUP_ID.Highest, SIMCONNECT_EVENT_FLAG.GROUPID_IS_PRIORITY);
        }

        public string Com1Spacing()
        {
            return _simConnectComController?.Com1Spacing;
        }
        public string Com2Spacing()
        {
            return _simConnectComController?.Com2Spacing;
        }

        public void ButtonDown(string strLayer, int buttonIndex)
        {
            if (SimConnect == null)
                return;

            if (strLayer != "LayerA" && strLayer != "LayerB")
            {
                _logger.LogError("Invalid layer: {Layer} when processing button down. Expected 'LayerA' or 'LayerB'.", strLayer);
                return;
            }
            EventsEnum eventsEnumItem = EventsEnum.NotSet;
            switch (buttonIndex)
            {
                case 1:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button1LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button1LayerBDown;
                            break;
                    }
                    break;
                case 2:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button2LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button2LayerBDown;
                            break;
                    }
                    break;
                case 3:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button3LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button3LayerBDown;
                            break;
                    }
                    break;
                case 4:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button4LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button4LayerBDown;
                            break;
                    }
                    break;
                case 5:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button5LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button5LayerBDown;
                            break;
                    }
                    break;
                case 6:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button6LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button6LayerBDown;
                            break;
                    }
                    break;
                case 7:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button7LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button7LayerBDown;
                            break;
                    }
                    break;
                case 8:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button8LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button8LayerBDown;
                            break;
                    }
                    break;
                case 9:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button9LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button9LayerBDown;
                            break;
                    }
                    break;
                case 10:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button10LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button10LayerBDown;
                            break;
                    }
                    break;
                case 11:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button11LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button11LayerBDown;
                            break;
                    }
                    break;
                case 12:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button12LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button12LayerBDown;
                            break;
                    }
                    break;
                case 13:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button13LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button13LayerBDown;
                            break;
                    }
                    break;
                case 14:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button14LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button14LayerBDown;
                            break;
                    }
                    break;
                case 15:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button15LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button15LayerBDown;
                            break;
                    }
                    break;
                case 16:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button16LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button16LayerBDown;
                            break;
                    }
                    break;
                case 17:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button17LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button17LayerBDown;
                            break;
                    }
                    break;
                case 18:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.Button18LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.Button18LayerBDown;
                            break;
                    }
                    break;
                default:
                    _logger.LogError("Invalid button index: {buttonIndex}.", buttonIndex);
                    return;
            }
            if (_simConnectEventComRadioSwapControlsByEventEnum.ContainsKey(eventsEnumItem))
            {
                _simConnectComController.Swap(_simConnectEventComRadioSwapControlsByEventEnum[eventsEnumItem]);
                return;
            }
            var param = DetermineSimConnectParameter(eventsEnumItem);
            SimConnect.TransmitClientEvent(SimConnect.SIMCONNECT_OBJECT_ID_USER, eventsEnumItem, param, NOTIFICATION_GROUP_ID.Highest, SIMCONNECT_EVENT_FLAG.GROUPID_IS_PRIORITY);
        }

        public void KnobButtonDown(string strLayer, int knobIndex)
        {
            if (SimConnect == null)
                return;

            if (strLayer != "LayerA" && strLayer != "LayerB")
            {
                _logger.LogError("Invalid layer: {Layer} when processing knob button down. Expected 'LayerA' or 'LayerB'.", strLayer);
                return;
            }
            EventsEnum eventsEnumItem = EventsEnum.NotSet;
            switch (knobIndex)
            {
                case 1:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.KnobButton1LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.KnobButton1LayerBDown;
                            break;
                    }
                    break;
                case 2:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.KnobButton2LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.KnobButton2LayerBDown;
                            break;
                    }
                    break;
                case 3:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.KnobButton3LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.KnobButton3LayerBDown;
                            break;
                    }
                    break;
                case 4:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.KnobButton4LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.KnobButton4LayerBDown;
                            break;
                    }
                    break;
                case 5:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.KnobButton5LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.KnobButton5LayerBDown;
                            break;
                    }
                    break;
                case 6:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.KnobButton6LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.KnobButton6LayerBDown;
                            break;
                    }
                    break;
                case 7:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.KnobButton7LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.KnobButton7LayerBDown;
                            break;
                    }
                    break;
                case 8:
                    switch (strLayer)
                    {
                        case "LayerA":
                            eventsEnumItem = EventsEnum.KnobButton8LayerADown;
                            break;
                        case "LayerB":
                            eventsEnumItem = EventsEnum.KnobButton8LayerBDown;
                            break;
                    }
                    break;
                default:
                    _logger.LogError("Invalid knob index: {knobIndex} when processing knob button down.", knobIndex);
                    return;
            }
            if (_simConnectEventComRadioSwapControlsByEventEnum.ContainsKey(eventsEnumItem))
            {
                _simConnectComController.Swap(_simConnectEventComRadioSwapControlsByEventEnum[eventsEnumItem]);
                return;
            }
            var param = DetermineSimConnectParameter(eventsEnumItem);
            SimConnect.TransmitClientEvent(SimConnect.SIMCONNECT_OBJECT_ID_USER, eventsEnumItem, param, NOTIFICATION_GROUP_ID.Highest, SIMCONNECT_EVENT_FLAG.GROUPID_IS_PRIORITY);
        }

        public void FaderMoved(string strLayer, int faderPosition)
        {
            if (SimConnect == null)
                return;

            if (strLayer != "LayerA" && strLayer != "LayerB")
            {
                _logger.LogError("Invalid layer: {Layer} when processing fader move. Expected 'LayerA' or 'LayerB'.", strLayer);
                return;
            }
            EventsEnum eventsEnumItem = EventsEnum.NotSet;
            switch (strLayer)
            {
                case "LayerA":
                    eventsEnumItem = EventsEnum.FaderLayerAMove;
                    break;
                case "LayerB":
                    eventsEnumItem = EventsEnum.FaderLayerBMove;
                    break;
            }
            var resultsTuple = DetermineFaderSimConnectParameter(eventsEnumItem, faderPosition);
            if (resultsTuple.Item1)
                SimConnect.TransmitClientEvent(SimConnect.SIMCONNECT_OBJECT_ID_USER, eventsEnumItem, resultsTuple.Item2, NOTIFICATION_GROUP_ID.Highest, SIMCONNECT_EVENT_FLAG.GROUPID_IS_PRIORITY);
        }

        private uint DetermineSimConnectParameter(EventsEnum eventsEnumItem)
        {
            uint param = 0;
            if (_simConnectEventUIntDataParametersByEventEnum.ContainsKey(eventsEnumItem))
                param = _simConnectEventUIntDataParametersByEventEnum[eventsEnumItem];
            else if (_simConnectEventToggleSimVarDatumNamesByEventEnum.ContainsKey(eventsEnumItem))
            {
                var simVarBoolDatumName = _simConnectEventToggleSimVarDatumNamesByEventEnum[eventsEnumItem];
                SimConnect.AddToDataDefinition(DEFINITIONS.BoolStruct, simVarBoolDatumName, "Boolean", SIMCONNECT_DATATYPE.INT32, 0.0f, SimConnect.SIMCONNECT_UNUSED);
                SimConnect.RegisterDataDefineStruct<BoolStruct>(DEFINITIONS.BoolStruct);
                _waitingForData = true;
                SimConnect.RequestDataOnSimObjectType(DataRequests.BoolRequest, DEFINITIONS.BoolStruct, 0, SIMCONNECT_SIMOBJECT_TYPE.USER);

                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (_waitingForData && sw.ElapsedMilliseconds < 500)
                {
                    SimConnect.ReceiveMessage();
                    if (_waitingForData)
                        Thread.Sleep(5);
                }

                if (_waitingForData)
                {
                    _logger.LogWarning($"Timed out waiting for SimVar {simVarBoolDatumName}", simVarBoolDatumName);
                    _waitingForData = false;
                }

                SimConnect.ClearDataDefinition(DEFINITIONS.BoolStruct);
                param = (uint)(_retreivedBoolValue ? 0 : 1);
            }
            return param;
        }

        private const int FaderMinValue = 0;
        private const int FaderMaxValue = 127;

        private Tuple<bool, uint> DetermineFaderSimConnectParameter(EventsEnum eventsEnumItem, int faderPosition)
        {
            bool matchedMinOrMax = false;
            uint param = 0;
            if (_simConnectEventMinMaxTogglesByEventEnum.ContainsKey(eventsEnumItem))
            {
                var minMaxTuple = _simConnectEventMinMaxTogglesByEventEnum[eventsEnumItem];
                if (faderPosition == FaderMinValue)
                {
                    param = (uint)minMaxTuple.Item1;
                    matchedMinOrMax = true;
                }
                else if (faderPosition == FaderMaxValue)
                {
                    param = (uint)minMaxTuple.Item2;
                    matchedMinOrMax = true;
                }
            }
            return new Tuple<bool, uint>(matchedMinOrMax, param);
        }

        private bool _retreivedBoolValue = false;

        enum NOTIFICATION_GROUP_ID
        {
            Highest = 1, //(int) SimConnect.SIMCONNECT_GROUP_PRIORITY_HIGHEST
        }

        //todo: how to deal with a second XTouch Mini?
        enum EventsEnum
        {
            NotSet,

            // layerA knobs
            Knob1LayerAIncrease,
            Knob1LayerADecrease,
            Knob2LayerAIncrease,
            Knob2LayerADecrease,
            Knob3LayerAIncrease,
            Knob3LayerADecrease,
            Knob4LayerAIncrease,
            Knob4LayerADecrease,
            Knob5LayerAIncrease,
            Knob5LayerADecrease,
            Knob6LayerAIncrease,
            Knob6LayerADecrease,
            Knob7LayerAIncrease,
            Knob7LayerADecrease,
            Knob8LayerAIncrease,
            Knob8LayerADecrease,

            // layerB knobs
            Knob1LayerBIncrease,
            Knob1LayerBDecrease,
            Knob2LayerBIncrease,
            Knob2LayerBDecrease,
            Knob3LayerBIncrease,
            Knob3LayerBDecrease,
            Knob4LayerBIncrease,
            Knob4LayerBDecrease,
            Knob5LayerBIncrease,
            Knob5LayerBDecrease,
            Knob6LayerBIncrease,
            Knob6LayerBDecrease,
            Knob7LayerBIncrease,
            Knob7LayerBDecrease,
            Knob8LayerBIncrease,
            Knob8LayerBDecrease,

            // layerA knob buttons
            KnobButton1LayerADown,
            KnobButton2LayerADown,
            KnobButton3LayerADown,
            KnobButton4LayerADown,
            KnobButton5LayerADown,
            KnobButton6LayerADown,
            KnobButton7LayerADown,
            KnobButton8LayerADown,

            // layerA buttons
            Button1LayerADown,
            Button2LayerADown,
            Button3LayerADown,
            Button4LayerADown,
            Button5LayerADown,
            Button6LayerADown,
            Button7LayerADown,
            Button8LayerADown,
            Button9LayerADown,
            Button10LayerADown,
            Button11LayerADown,
            Button12LayerADown,
            Button13LayerADown,
            Button14LayerADown,
            Button15LayerADown,
            Button16LayerADown,
            Button17LayerADown,
            Button18LayerADown,

            // layerB knob buttons
            KnobButton1LayerBDown,
            KnobButton2LayerBDown,
            KnobButton3LayerBDown,
            KnobButton4LayerBDown,
            KnobButton5LayerBDown,
            KnobButton6LayerBDown,
            KnobButton7LayerBDown,
            KnobButton8LayerBDown,

            // layerB buttons
            Button1LayerBDown,
            Button2LayerBDown,
            Button3LayerBDown,
            Button4LayerBDown,
            Button5LayerBDown,
            Button6LayerBDown,
            Button7LayerBDown,
            Button8LayerBDown,
            Button9LayerBDown,
            Button10LayerBDown,
            Button11LayerBDown,
            Button12LayerBDown,
            Button13LayerBDown,
            Button14LayerBDown,
            Button15LayerBDown,
            Button16LayerBDown,
            Button17LayerBDown,
            Button18LayerBDown,

            // Fader
            FaderLayerAMove,
            FaderLayerBMove,
        }


        private enum DataRequests
        {
            BoolRequest,
        }

        private enum SystemStateRequests
        {
            AircraftLoaded
        }

        private enum SystemEvents
        {
            AircraftLoaded
        }

        private enum DEFINITIONS
        {
            BoolStruct
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct StringsStructs
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 0x100)]
            public string value;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BoolStruct
        {
            public bool value;
        }

        private static string GetSimConnectExceptionDescription(uint exceptionCode)
        {
            switch (exceptionCode)
            {
                case 1: return "ERROR_NONE: No error.";
                case 2: return "ERROR_FAIL: Generic failure.";
                case 3: return "ERROR_SENDID: Unknown SendID.";
                case 4: return "ERROR_RECEIVEID: Unknown ReceiveID.";
                case 5: return "ERROR_UNRECOGNIZED_ID: Unrecognized ID.";
                case 6: return "ERROR_UNOPENED: SimConnect not opened.";
                case 7: return "ERROR_VERSION: Incorrect SimConnect version.";
                case 8: return "ERROR_TOO_MANY_GROUPS: Too many notification groups.";
                case 9: return "ERROR_NAME_UNRECOGNIZED: Unrecognized name.";
                case 10: return "ERROR_SIZE_MISMATCH: Data size mismatch.";
                case 11: return "ERROR_UNRECOGNIZED_REQUEST: Unrecognized request.";
                case 12: return "ERROR_SIMOBJECT: Invalid sim object.";
                case 13: return "ERROR_DATA: Invalid data.";
                case 14: return "ERROR_ALREADY_DEFINED: Already defined.";
                case 15: return "ERROR_INVALID_ARG: Invalid argument.";
                case 16: return "ERROR_DESTINATION: Invalid destination.";
                case 17: return "ERROR_TAG_LIMIT: Too many tags.";
                case 18: return "ERROR_EVENT_ID: Invalid event ID.";
                case 19: return "ERROR_DATA_DEFINITION: Invalid data definition.";
                case 20: return "ERROR_DATA_TYPE: Invalid data type.";
                case 21: return "ERROR_DIMENSION: Invalid dimension.";
                case 22: return "ERROR_TOO_MANY_OBJECTS: Too many objects.";
                case 23: return "ERROR_EVENT_NAME: Invalid event name.";
                case 24: return "ERROR_CREATE_OBJECT_FAILED: Failed to create object.";
                case 25: return "ERROR_LOADING: SimConnect is loading.";
                default: return "Unknown SimConnect error code.";
            }
        }
    }


}

