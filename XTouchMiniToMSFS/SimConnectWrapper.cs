using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.FlightSimulator.SimConnect;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace XTouchMiniToMSFS
{
    internal class SimConnectWrapper
    {
        private readonly ILogger _logger;
        public SimConnect SimConnect { get; private set; }
        private const int WM_USER_SIMCONNECT = 0x402;

        public SimConnectWrapper()
        {
            _logger = LoggingConfig.LoggerFactory.CreateLogger<SimConnectWrapper>();
        }

        public void Init()
        {
            try
            {
                SimConnect = new SimConnect("XTouchMiniToMSFS", (IntPtr)0, WM_USER_SIMCONNECT, null, 0);

                SimConnect.OnRecvOpen += new SimConnect.RecvOpenEventHandler(simconnect_OnRecvOpen);
                SimConnect.OnRecvQuit += new SimConnect.RecvQuitEventHandler(simconnect_OnRecvQuit);
                SimConnect.OnRecvException += new SimConnect.RecvExceptionEventHandler(simconnect_OnRecvException);

                //////////////////////////////////

                SimConnect.OnRecvEventFilename += new SimConnect.RecvEventFilenameEventHandler(simconnect_OnRecvEventFilename);
                SimConnect.SubscribeToSystemEvent(SystemEvents.AircraftLoaded, "AircraftLoaded");


                SimConnect.OnRecvSystemState += new SimConnect.RecvSystemStateEventHandler(simconnect_OnRecvSystemState);
                // get the loaded aircraft and load the event bindings for it
                SimConnect.RequestSystemState(SystemStateRequests.AircraftLoaded, "AircraftLoaded");
                System.Threading.Thread.Sleep(1000); //todo: is this even needed?
                SimConnect.ReceiveMessage();
                var configFile = "";
                if (string.IsNullOrEmpty(_loadedAircraft) || _loadedAircraft.Equals("."))
                {
                    configFile = $"{_defaultConfigFileName}";
                }
                else
                    configFile = $"{_loadedAircraft}.json";

                LoadEventBindings(configFile);
                //////////////////////////////////

                SimConnect.OnRecvSimobjectDataBytype += new SimConnect.RecvSimobjectDataBytypeEventHandler(simconnect_OnRecvSimobjectDataBytype);
            }
            catch (COMException exception)
            {
                //_logger.LogError($"COMException connecting to MSFS: {exception.Message}\n{exception.StackTrace}");
                _logger.LogInformation($"Failed to connect to MSFS");
                CloseConnection();
            }
            catch (Exception exception)
            {
                _logger.LogError($"Exception connecting to MSFS: {exception.Message}\n{exception.StackTrace}");
                CloseConnection();
            }
        }

        public void CheckForEvents()
        {
            SimConnect.ReceiveMessage();
        }

        private Dictionary<Enum, uint> _simConnectEventUIntDataParametersByEventEnum = new Dictionary<Enum, uint>();
        private Dictionary<Enum, string> _simConnectEventToggleSimVarDatumNamesByEventEnum = new Dictionary<Enum, string>();


        // Define a DTO for deserialization
        [DataContract]
        class EventBinding
        {
            [DataMember]
            public string XTouchMiniEvent { get; set; }
            [DataMember]
            public string SimConnectEvent { get; set; }
            [DataMember]
            public string Parameter { get; set; }
        }

        //todo: add command line folder to look for config files in. If not provided, use current directory.
        private void LoadEventBindings(string configFile)
        {
            // Clear previous bindings
            _simConnectEventUIntDataParametersByEventEnum.Clear();
            _simConnectEventToggleSimVarDatumNamesByEventEnum.Clear();

            if (!File.Exists(configFile))
            {
                _logger.LogInformation($"Config file not found: {configFile}. Will use {_defaultConfigFileName}");
                if (!File.Exists(_defaultConfigFileName))
                {
                    _logger.LogError($"Default config file not found: {_defaultConfigFileName}. Cannot proceed without a valid config file.");
                    return;
                }
                configFile = _defaultConfigFileName;
            }

            _logger.LogInformation("Loading event bindings from config file: " + configFile);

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
                _logger.LogError($"Error reading config file {configFile}: {ex.Message}");
                return;
            }

            foreach (var binding in bindings)
            {
                if (string.IsNullOrEmpty(binding.XTouchMiniEvent) || string.IsNullOrEmpty(binding.SimConnectEvent))
                {
                    _logger.LogError($"Invalid binding entry in config: {binding.XTouchMiniEvent} / {binding.SimConnectEvent}");
                    continue;
                }

                EventsEnum eventsEnumItem;
                if (!Enum.TryParse<EventsEnum>(binding.XTouchMiniEvent, out eventsEnumItem))
                {
                    _logger.LogError($"Unknown event binding: {binding.XTouchMiniEvent}. Ignoring");
                    continue;
                }

                var strSimConnectEvent = binding.SimConnectEvent;
                uint simConnectEventDataUIntValue = 0;

                if (!string.IsNullOrEmpty(binding.Parameter))
                {
                    if (binding.Parameter.StartsWith("TOGGLE="))
                    {
                        var simVarDatumName = binding.Parameter.Substring("TOGGLE=".Length).Trim();
                        _simConnectEventToggleSimVarDatumNamesByEventEnum.Add(eventsEnumItem, simVarDatumName);
                        _logger.LogTrace($"Mapping event {eventsEnumItem} to SimConnect event {strSimConnectEvent} as a TOGGLE with SimVar {simVarDatumName}");
                    }
                    else if (UInt32.TryParse(binding.Parameter, out simConnectEventDataUIntValue))
                    {
                        _simConnectEventUIntDataParametersByEventEnum.Add(eventsEnumItem, simConnectEventDataUIntValue);
                        _logger.LogTrace($"Mapping event {eventsEnumItem} to SimConnect event {strSimConnectEvent} and value {simConnectEventDataUIntValue}");
                    }
                    else
                    {
                        _logger.LogError($"Error converting data value to uint for event binding {binding.XTouchMiniEvent}: {binding.Parameter}");
                        continue;
                    }
                }
                else
                {
                    _logger.LogTrace($"Mapping event {eventsEnumItem} to SimConnect event {strSimConnectEvent}");
                }

                SimConnect.MapClientEventToSimEvent(eventsEnumItem, strSimConnectEvent);
            }
        }


        private void simconnect_OnRecvException(SimConnect sender, SIMCONNECT_RECV_EXCEPTION data)
        {
            _logger.LogError($"Exception received from MSFS: {((uint)data.dwException)}");
        }

        private void simconnect_OnRecvOpen(SimConnect sender, SIMCONNECT_RECV_OPEN data)
        {
            _logger.LogTrace($"Connected to MSFS");
        }

        private void simconnect_OnRecvQuit(SimConnect sender, SIMCONNECT_RECV data)
        {
            _logger.LogTrace($"MSFS has exited");
            CloseConnection();
        }

        public void End()
        {
            _logger.LogTrace($"Ending MSFS session");
            CloseConnection();
        }

        private void CloseConnection()
        {
            if (SimConnect != null)
            {
                SimConnect.Dispose();
                SimConnect = null;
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
                _logger.LogError($"Unknown request ID from MSFS: {(uint)data.dwRequestID}");
            }
        }

        private const string _defaultConfigFileName = "XTouchMiniToMSFS.json"; 

        private string _loadedAircraft = string.Empty;

        private void simconnect_OnRecvEventFilename(SimConnect sender, SIMCONNECT_RECV_EVENT_FILENAME data)
        {
            if (data.uEventID == (uint)SystemEvents.AircraftLoaded)
            {
                // The filename of the loaded aircraft is in data.szFilename
                string loadedAircraftFullPath = data.szFileName;
                _logger.LogInformation($"New aircraft loaded: {loadedAircraftFullPath}");

                // loadedAircraftFullPath will be something like "c:\users\derek\appdata\local\packages\microsoft.flightsimulator_8wekyb3d8bbwe\localcache\packages\official\onestore\asobo-aircraft-c172sp-as1000\simobjects\airplanes\asobo_c172sp_as1000\aircraft.cfg"
                const string prefix = "simobjects\\airplanes\\";
                const string suffix = "\\aircraft.cfg";
                
                string pathLower = loadedAircraftFullPath.ToLowerInvariant();

                int prefixIndex = pathLower.IndexOf(prefix);
                int suffixIndex = pathLower.LastIndexOf(suffix);

                if (prefixIndex >= 0 && suffixIndex > prefixIndex)
                {
                    int start = prefixIndex + prefix.Length;
                    int length = suffixIndex - start;
                    _loadedAircraft = loadedAircraftFullPath.Substring(start, length);
                    // result will be "asobo_c172sp_as1000"
                }
                else
                {
                    _logger.LogWarning($"Unexpected LoadedAircraft path format from MSFS: {loadedAircraftFullPath}"); 
                    _loadedAircraft = "";
                }
                var configFile = "";
                if (string.IsNullOrEmpty(_loadedAircraft) || _loadedAircraft.Equals("."))
                {
                    configFile = $"{_defaultConfigFileName}";
                }
                else
                    configFile = $"{_loadedAircraft}.json";

                LoadEventBindings(configFile);
            }
            else
            {
                _logger.LogError($"Unhandled event ID from MSFS: {(uint)data.uEventID}. Ignoring");
            }
        }


        private void simconnect_OnRecvSystemState(SimConnect sender, SIMCONNECT_RECV_SYSTEM_STATE data)
        {
            if (data.dwRequestID == (uint)SystemStateRequests.AircraftLoaded)
            {
                var loadedAircraftFullPath = (string)data.szString;
                // loadedAircraftFullPath will be "SimObjects\Airplanes\Carenado_C182RG\aircraft.CFG"
                const string prefix = "SimObjects\\Airplanes\\";
                const string suffix = "\\aircraft.CFG";
                if (loadedAircraftFullPath.StartsWith(prefix) && loadedAircraftFullPath.EndsWith(suffix))
                {
                    _loadedAircraft = loadedAircraftFullPath.Substring(
                        prefix.Length,
                        loadedAircraftFullPath.Length - prefix.Length - suffix.Length
                    );
                }
                else
                {
                    _logger.LogWarning($"Unexpected LoadedAircraft path format from MSFS: {loadedAircraftFullPath}."); 
                    _loadedAircraft = "";
                }
            }
            else
            {
                _logger.LogError($"Unknown request ID from MSFS: {(uint)data.dwRequestID}");
            }
        }


        private bool _waitingForData = false;

        //public void RequestData()
        //{
        //    SimConnect.RequestDataOnSimObjectType(DataRequests.RequestAll, DEFINITIONS.Struct1, 0, SIMCONNECT_SIMOBJECT_TYPE.USER);
        //    _waitingForData = true;
        //    while (_waitingForData)
        //    {
        //        SimConnect.ReceiveMessage(); // Process any pending SimConnect messages
        //        System.Threading.Thread.Sleep(50); // Small delay to avoid busy-waiting
        //    }
        //}

        /// <summary>
        /// 
        /// </summary>
        /// <param name="knobIndex"></param>
        /// <param name="isPositive"></param>
        /// <param name="magnitude"></param>
        public void KnobChange(string strLayer, int knobIndex, bool isPositive, int magnitude)
        {
            if (strLayer != "LayerA" && strLayer != "LayerB")
            {
                _logger.LogError($"Invalid knob layer: {strLayer}. Expected 'LayerA' or 'LayerB'.");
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
                    _logger.LogError($"Invalid knob index: {knobIndex}.");
                    return;
            }
            uint param = 0;
            if (_simConnectEventUIntDataParametersByEventEnum.ContainsKey(eventsEnumItem))
                param = _simConnectEventUIntDataParametersByEventEnum[eventsEnumItem];

            for (int i = 0; i < magnitude; i++)
                SimConnect.TransmitClientEvent(SimConnect.SIMCONNECT_OBJECT_ID_USER, eventsEnumItem, param, NOTIFICATION_GROUP_ID.Highest, SIMCONNECT_EVENT_FLAG.GROUPID_IS_PRIORITY);
        }

        public void ButtonDown(string strLayer, int buttonIndex)
        {
            if (strLayer != "LayerA" && strLayer != "LayerB")
            {
                _logger.LogError($"Invalid knob layer: {strLayer}. Expected 'LayerA' or 'LayerB'.");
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
                    _logger.LogError($"Invalid button index: {buttonIndex}.");
                    return;
            }
            //todo: put this into a method as we'll need to call these for knobs and knob buttons as well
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
                while (_waitingForData)
                {
                    SimConnect.ReceiveMessage();
                    //todo: avoid blocking indefinitely. 
                    if (_waitingForData)
                        System.Threading.Thread.Sleep(50); 
                }
                SimConnect.ClearDataDefinition(DEFINITIONS.BoolStruct);
                param = (uint)(_retreivedBoolValue ? 0 : 1);
            }
            SimConnect.TransmitClientEvent(SimConnect.SIMCONNECT_OBJECT_ID_USER, eventsEnumItem, param, NOTIFICATION_GROUP_ID.Highest, SIMCONNECT_EVENT_FLAG.GROUPID_IS_PRIORITY);
        }

        private bool _retreivedBoolValue = false;

        enum NOTIFICATION_GROUP_ID
        {
            Highest = 1 //(int) SimConnect.SIMCONNECT_GROUP_PRIORITY_HIGHEST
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

    }


}

