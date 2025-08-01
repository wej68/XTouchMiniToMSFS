# XTouchMiniToMSFS
Standalone Windows program to map Behringer X-Touch Mini controls to Microsoft Flight Simulator (MSFS)

# Features
- Each X-Touch Mini control event can be mapped to any appropriate SimConnect event
- Most SimConnect events that support increment/decrement or an on/off value can be used. 
- Supports XTouch Mini's A and B banks
- Can have a different mapping for each aircraft

# Limitations
- The program does not support multiple X-Touch Minis 
- Currently only supports specific actions for knobs "left" or "right", buttons and knob buttons "down", and fader "move".
  - Support for button and knob button "up" maybe in the future.
  - See Configuration section below for supported actions
- Need to restart the program to apply changes to the mapping. (They're also reloaded when a flight or a plane is loaded in MSFS.)
- Doesn't support anything more complex than a single SimConnect event per control. There's no ability to chain events or use conditions etc.
- Doesn't support setting the X-Touch Mini's LEDs. The program only reads the state of the controls and sends events to MSFS.

# 3rd party libraries used
- Jon Skeet's XTouch Mini library: https://github.com/jskeet/DemoCode/tree/main/XTouchMini

# Installation
- todo

# Configuration
- todo

# Troubleshooting 
- By default, logs are written to the `C:\Logs` folder. You can change this in the App.config file. Search for "serilog:write-to:File.path".
- You can set the logging level in the App.config file as well. Search for "serilog:minimum-level".

# Development
- todo
