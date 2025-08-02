# XTouchMiniToMSFS
Standalone Windows program to map Behringer X-Touch Mini controls to Microsoft Flight Simulator (MSFS)

# Features
- Each X-Touch Mini control event can be mapped to any appropriate SimConnect event
- Most SimConnect events that support increment/decrement or an on/off value can be used. 
- Supports XTouch Mini's A and B banks
- Can have a different mapping for each aircraft

# Limitations
- The program does not support multiple X-Touch Minis 
- Currently doesn't support the button and knob button "up" events. Maybe in the future.
- See Configuration section below for supported actions. It's pretty limited but should cover most of the common use cases.
- Need to restart the program to apply changes to the mapping. (They're also reloaded when a flight or a plane is loaded in MSFS.)
- Doesn't support anything more complex than a single SimConnect event per control. There's no ability to chain events or use conditions etc.
- Doesn't support setting the X-Touch Mini's LEDs. The program only reads the state of the controls and sends events to MSFS.

# Installation
- Grab the zip file by going to the [github project Releases url](https://github.com/wej68/XTouchMiniToMSFS/releases). Click the zip file link, named `XTouchMiniToMSFS.zip`, for the latest release.
- Unzip the contents to a folder of your choice.
- Run the `XTouchMiniToMSFS.exe` file. Or better yet, create a Windows shortcut as described in the Configuration section below.

# Uninstallation
- Just delete the folder where you unzipped the program. There's no registry entries or anything else that needs to be cleaned up.
- If you created your own custom mappings folder, you can delete that as well.

# Configuration
- The program uses the `XTouchMiniToMSFS.exe.config` file for high level configuration. You can change the log file location, format, and logging level here.

- JSON files are used for mapping X-Touch Mini actions to MSFS events. 
  - The program will look for a json file with the same name as the loaded aircraft in the user's current folder. (The exact aircraft name will be shown in the running program, you'll just need to add a ".json" to it)
  - If it doesn't find one, it will look for a file named "default.json" in that same folder.
  - If it doesn't find that one, then it will use the `XTouchMiniToMSFS.json` that's shipped with the program in the same folder as the executable. 
- It's recommended you create a folder for your custom mappings files, e.g. `C:\MyXTouchMiniToMSFS-mappings`, and copy the shipped `XTouchMiniToMSFS.json` file there, renaming it to "default.json", rather than changing `XTouchMiniToMSFS.json` which will get overrwitten if you re-install the program 
- Create a Windows shortcut to the program executable and set the "Start in" folder to your custom mappings folder. This way, the program will always look for the JSON files in that folder.

- Out of the box, the shipped configuration has:
  - Layer A:
    - The COM 1 radio's frequency via knob 1 (Mhz) and knob 2 (Hz). Then NAV 1 radio's frequency via knob 3 (Mhz) and knob 4 (Hz). So basically like an old Cessna radio.
    - And then the 2nd radio is the remaining knobs... COM 2's knobs are 5 and 6, NAV 2 is knobs 7 and 8.
    - The button below the COM radio's first knob is used to swap the COM radio's active frequency. Same for the NAV radios.
    - The button below the above COM radio's frequency swap knob turns on the Mic for that radio. The button to it's right toggles the Receive. I.e., the common annunciator functions.
    - The fader is used to toggle the landing gear.
    - The knob buttons aren't used in this layer.
  - Layer B:
    - Knob 1 is OBS 1. Knob 2 is OBS 2
    - Knob 3 and 4 aren't used
    - Knob 5 is heading bug, knob 6 is DG drift adjustment
    - Knob 6 is altitude bug, knob 8 is barometric pressure adjustment
    - The buttons, knob buttons, and fader aren't used in this layer.

- The JSON files are hopefully straightforward. See the `Documentation` entries in the `XTouchMiniToMSFS.json` file for details on how to configure the mappings.
  - The `XTouchMiniEvent` values are specific to this program. They're made up as follows: [control][index][layer][action]
    - where:
      - `control` is the type of control (e.g. `Knob`, `Button`, `KnobButton`, `Fader`)
      - `index` is the index of the control (1-8 for Knobs and KnobButtons, 1-16 for Buttons, N/A for Fader)
      - `layer` is the bank layer (either `LayerA` or `LayerB`)
      - `action` is the control's action (e.g. `Increase` or `Decrease` for Knobs, `Up` or `Down` for Buttons and KnobButtons, and `Move` for Fader)
  - The `SimConnectEvent` values are the SimConnect events you want to map to the X-Touch Mini controls. 
    - The program only supports certain flavors of events and then only for certain X-Touch Mini controls. Basically any increment and decrement ones, "set on" ones, and boolean toggles. 
    - The fader control only supports it's use as an on/off switch, which is pretty lame. I couldn't think of much use for the fader so added this support so I could use it as the landing gear lever.
    - See [here](https://docs.flightsimulator.com/html/Programming_Tools/Event_IDs/Event_IDs.htm) for the list of events.
  - The `Parameter` field is used to pass additional parameters to the SimConnect event. 
    - See the examples in the `XTouchMiniToMSFS.json` file for examples on how and when to use it. It's only used for certain events. 
    - The TOGGLE directive requires a SimVariable name. Those can be found [here](https://docs.flightsimulator.com/html/Programming_Tools/SimVars/Simulation_Variables.htm)

# Troubleshooting 
- By default, logs are written to the `C:\Logs` folder. You can change this in the `XTouchMiniToMSFS.exe.config` file. Search for "serilog:write-to:File.path".
- You can set the logging level in the `XTouchMiniToMSFS.exe.config` file as well. Search for "serilog:minimum-level".

# Development
- todo

# 3rd party libraries used
- Jon Skeet's XTouch Mini library: https://github.com/jskeet/DemoCode/tree/main/XTouchMini

