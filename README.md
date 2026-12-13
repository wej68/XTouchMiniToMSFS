# XTouchMiniToMSFS
Standalone Windows program to map Behringer X-Touch Mini controls to Microsoft Flight Simulator (MSFS)

# Features
- Each X-Touch Mini control event can be mapped to any appropriate SimConnect event
- Most SimConnect events that support increment/decrement or an on/off value can be used. 
- Supports XTouch Mini's A and B banks
- Can have a different mapping for each aircraft
- Very lightweight with minimal memory, (about 10MB), and virtually 0% CPU usage

# Limitations
- Currently only supports MSFS 2020. I don't have MSFS 2024 so I can't test it with that. It might work, I have no idea.
- The program does not support multiple X-Touch Minis 
- Currently doesn't support the button and knob button "up" events. Maybe in the future.
- See Configuration section below for supported actions. It's pretty limited but should cover most of the common use cases.
- Doesn't support anything more complex than a single SimConnect event per control. There's no ability to chain events or use conditions etc.
- Doesn't support setting the X-Touch Mini's LEDs. The program only reads the state of the controls and sends events to MSFS. I only fly in VR so never see the LEDs...

# Installation
- Grab the zip file by going to the [github project Releases url](https://github.com/wej68/XTouchMiniToMSFS/releases). Click the zip file link, named `XTouchMiniToMSFS.zip`, for the latest release.
- Unzip the contents to a folder of your choice.

# Running the program
- Run the `XTouchMiniToMSFS.exe` file. Or better yet, create a Windows shortcut as described in the Configuration section below.

# Uninstallation
- Just delete the folder where you unzipped the program. The install doesn't alter the Windows Registry and there's nothing added to any MSFS folders.
- If you created your own custom mappings folder, you can delete that as well.

# Configuration
- JSON files are used for mapping X-Touch Mini actions to MSFS events. 
  - The program will look for a json file with the same name as the loaded aircraft in the user's current folder. The exact aircraft name will be shown in the running program so you'll know what it expects, you'll just need to add a ".json" to it.
  - If it doesn't find one, it will look for a file named "default.json" in that same folder.
  - If it doesn't find that one, then it will use the `XTouchMiniToMSFS.json` that's shipped with the program in the same folder as the executable. 
- It's recommended you create a folder for your custom mappings files, e.g. `C:\MyXTouchMiniToMSFS-mappings`. You can copy the shipped `XTouchMiniToMSFS.json` file there, renaming it to "default.json". This is preferable to making changes to the shipped `XTouchMiniToMSFS.json` which will get overrwitten if you re-install the program. 
- It's also recommended that you create a Windows shortcut to the program executable and set the "Start in" folder to your custom mappings folder. This way, the program will always look for your JSON files in that folder.

- Out of the box, the shipped configuration has:
  - Layer A:
    - The COM 1 radio's frequency via knob 1 (Mhz) and knob 2 (kHz). Then NAV 1 radio's frequency via knob 3 (Mhz) and knob 4 (kHz). So basically like an old Cessna radio.
    - COM/NAV 2 is the same but on the rightmost 4 knobs.
    - Either the Mhz or kHz knob button on the COM and NAV radios swaps the active frequency.
    - The left most buttons are arranged like a common audio panel. The first column of buttons is for COM1, then COM2, NAV1, NAV2.
        - The top buttons toggle the Receive.
        - The bottom buttons, (just for the COM radios), activates the Mic (and Receive) for that radio.
    - The fader is used to toggle the landing gear.
  - Layer B:
    - Knob 1 is OBS 1. Knob 2 is OBS 2.
    - Knob 3 isn't used.
    - Knob 4 is barometric pressure adjustment. knob 5 is DG drift adjustment.
    - Knob 6 isn't used.
    - Knob 7 is altitude bug, knob 8 is heading bug,
    - The button below the COM1 left knob toggles between 25 kHz and 8.33 kHz modes. 
    - The button below the COM2 right knob does the same

- The JSON files are hopefully straightforward. See the `Documentation` entries in the `XTouchMiniToMSFS.json` file for details on how to configure the mappings.
  - The `XTouchMiniEvent` values are specific to this program. They're made up as follows: [control][index][layer][action]
    - where:
      - `control` is the type of control (e.g. `Knob`, `Button`, `KnobButton`, `Fader`)
      - `index` is the index of the control (1-8 for Knobs and KnobButtons, 1-16 for Buttons, N/A for Fader)
      - `layer` is the bank layer (either `LayerA` or `LayerB`)
      - `action` is the control's action (e.g. `Increase` or `Decrease` for Knobs, `Up` or `Down` for Buttons and KnobButtons, and `Move` for Fader)
  - The `SimConnectEvent` values are the SimConnect events you want to map to the X-Touch Mini controls. 
    - The program only supports certain flavors of events and then only for certain X-Touch Mini controls. Basically any increment and decrement ones, "set on" ones, and boolean toggles. 
    - The fader control is only supported as an on/off switch, which is pretty lame. I couldn't think of much use for the fader so added this support so I could use it as the landing gear lever.
    - See [here](https://docs.flightsimulator.com/html/Programming_Tools/Event_IDs/Event_IDs.htm) for the list of SimConnect events.
  - The `Parameter` field is used to pass additional parameters to the SimConnect event. 
    - See the examples in the `XTouchMiniToMSFS.json` file for examples on how and when to use it. It's only used for certain events. 
    - The TOGGLE directive requires a SimVariable name. Those can be found [here](https://docs.flightsimulator.com/html/Programming_Tools/SimVars/Simulation_Variables.htm)

- The program uses the `XTouchMiniToMSFS.exe.config` file for a very few high level configuration items: You can change the log file location, format, and logging level here.

# Common Problems

- When using the COM_RADIO_WHOLE_INC/DEC and COM_RADIO_FRACT_INC/_DEC events, MSFS has a bug if the radio is set to 8.33 kHz spacing. Many radios are initialized to this. This manifests itself by the kHz, and subsequently the MHz knob, stop working. The fix for this is to set the radio to 25 kHz mode. In the default mapping, there's a button for this, but you could do the same mapping for another button. This workaround is fine in the US airspace. To properly support 8.33 kHz spacing, you should use the COM_STBY_RADIO_SET_HZ events. I've written code to handle these specifically. This also supports 25 kHz spacing and generally works a little better than using COM_RADIO_WHOLE_INC/DEC and COM_RADIO_FRACT_INC/_DEC

# Troubleshooting 
- As shipped, logs are written to the `C:\Logs` folder. You can change this in the `XTouchMiniToMSFS.exe.config` file. Search for "serilog:write-to:File.path".
- You can set the logging level in the `XTouchMiniToMSFS.exe.config` file as well. Search for "serilog:minimum-level".

# Development
- todo

# 3rd party libraries used
- Jon Skeet's XTouch Mini library: https://github.com/jskeet/DemoCode/tree/main/XTouchMini

