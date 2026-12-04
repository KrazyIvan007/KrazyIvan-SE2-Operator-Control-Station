from pathlib import Path
from xml.etree import ElementTree
from reportlab.lib import colors
from reportlab.lib.enums import TA_LEFT
from reportlab.lib.styles import ParagraphStyle
from reportlab.platypus import Paragraph
from reportlab.pdfgen import canvas

root = Path(__file__).resolve().parent
version = ElementTree.parse(root / "VkbHosasControl.csproj").findtext(".//Version")
if not version:
    raise ValueError("Missing app release version")
pdf = root / "Operator's Manual.pdf"
page = canvas.Canvas(str(pdf), pagesize=(612, 792))
page.setTitle(f"KrazyIvan's SE2 Controls - Operator's Manual v{version}")
page.setAuthor("KrazyIvan's SE2 Controls")
ink = colors.HexColor("#172535")
muted = colors.HexColor("#41566C")
accent = colors.HexColor("#00667D")
paper = colors.HexColor("#EAF4F8")
styles = {
    "section": ParagraphStyle("section", fontName="Helvetica-Bold", fontSize=15, leading=18, textColor=ink),
    "body": ParagraphStyle("body", fontName="Helvetica", fontSize=11, leading=16, textColor=muted, alignment=TA_LEFT),
}

def draw(text, y, style="body", left=48, width=516):
    paragraph = Paragraph(text, styles[style])
    _, height = paragraph.wrap(width, 720)
    paragraph.drawOn(page, left, y-height)
    return y-height

def block(y, title, paragraphs):
    y = draw(title,y,"section")-7
    for paragraph in paragraphs:
        y = draw(paragraph,y)-11
    return y-5

def header(number, title, subtitle, anchor):
    page.bookmarkPage(anchor)
    page.addOutlineEntry(title, anchor, level=0)
    page.setFillColor(ink)
    page.rect(0, 664, 612, 128, fill=1, stroke=0)
    page.setFillColor(colors.HexColor("#8DE8FB"))
    page.setFont("Helvetica-Bold", 10)
    page.drawString(48, 757, "KRAZYIVAN'S SE2 CONTROLS")
    page.drawRightString(564, 757, f"OPERATOR'S MANUAL  /  v{version}")
    page.setFillColor(colors.white)
    page.setFont("Helvetica-Bold", 30)
    page.drawString(48, 711, title)
    page.setFillColor(colors.HexColor("#C6D8E8"))
    page.setFont("Helvetica", 10.5)
    page.drawString(48, 683, subtitle)
    logo_x, logo_y, logo_width = 428, 681, 136
    logo_scale = logo_width / 657
    logo_height = 293 * logo_scale
    page.saveState()
    oval = page.beginPath()
    oval.ellipse(logo_x, logo_y, logo_width, logo_height)
    page.clipPath(oval, fill=0, stroke=0)
    page.drawImage(str(root / "Assets" / "KrazyIvanLogo.jpg"),
                   logo_x - 55 * logo_scale, logo_y - 239 * logo_scale,
                   width=757 * logo_scale, height=760 * logo_scale)
    page.restoreState()
    page.setStrokeColor(colors.HexColor("#C8D8E0"))
    page.line(48, 48, 564, 48)
    page.setFillColor(muted)
    page.setFont("Helvetica", 9)
    if number == 1:
        page.drawString(48, 31, "Space Engineers 2 Operator Control Station")
    else:
        page.setFillColor(accent)
        page.drawString(48, 31, "Back to contents")
        page.linkRect("", "contents", (45, 27, 128, 41), relative=0, thickness=0)
    page.setFillColor(muted)
    page.drawRightString(564,31,f"{number:02d} / 07")
    return 630

def finish(y):
    if y < 62:
        raise ValueError("Manual page overflow")
    page.showPage()

def contents_row(y, index, title, summary, anchor, number):
    page.setFillColor(paper)
    page.roundRect(48, y-56, 516, 54, 7, fill=1, stroke=0)
    page.setFillColor(accent)
    page.setFont("Helvetica-Bold", 11)
    page.drawString(62,y-24,index)
    page.drawRightString(548,y-24,f"{number:02d}")
    page.setFillColor(ink)
    page.setFont("Helvetica-Bold", 14)
    page.drawString(98,y-24,title)
    draw(summary,y-31,left=98,width=424)
    page.linkRect("",anchor,(48,y-56,564,y-2),relative=0,thickness=0)
    return y-57

def diagram_box(x,y,w,label):
    page.setFillColor(paper)
    page.roundRect(x,y,w,24,4,fill=1,stroke=0)
    page.setFillColor(ink)
    page.setFont("Helvetica-Bold",9)
    page.drawCentredString(x+w/2,y+8,label)

def arrow(x,y,to):
    page.setStrokeColor(accent)
    page.setLineWidth(1.2)
    page.line(x,y,to,y)
    page.line(to,y,to-4,y+3)
    page.line(to,y,to-4,y-3)

y=header(1,"Operator's Manual","Controller mapping, saved profiles, and cockpit tracking.", "contents")
y=draw("Table of contents",y,"section")-14
y=contents_row(y,"01","Install or update on Windows","Add the app to Start and back up profiles during updates.","install",2)
y=contents_row(y,"02","Set up your hardware","Identify sticks and panels, then save and restore hardware profiles.","hardware",3)
y=contents_row(y,"03","Assign your controls","Search, clear, and tune buttons, axes, and whole hats.","bindings",4)
y=contents_row(y,"04","Tobii and launch","Choose tracking contexts and test camera movement in SE2.","tobii",5)
y=contents_row(y,"05","Set up OpenTrack","Download, configure, and verify the local UDP fallback.","opentrack",6)
y=contents_row(y,"06","Flight MFDs","Set up floating cockpit displays and their shortcuts.","mfd",7)
y=draw("Use <b>App Settings</b> beneath Launch to set text size (50% to 200%, default 100%). Exit Steam before adding or removing a local Library shortcut from the same window.",y-2)-4
y=draw("Tracking paths", y-10,"section")-13
for label in ("Direct Tobii runtime","OpenTrack UDP bridge"):
    diagram_box(48,y-26,137,label)
    diagram_box(221,y-26,161,"SE2 Controls plugin")
    diagram_box(418,y-26,146,"SE2 render camera")
    arrow(190,y-14,215)
    arrow(387,y-14,412)
    y-=39
y=draw("Choose the source in Eye Tracker Setup. OpenTrack is the fallback when direct tracking cannot provide live pose data.",y-1)
finish(y)

y=header(2,"Install or update","Set up the app, keep your profiles, and launch from Start.","install")
y=block(y,"Install from Setup",[
    "Install the Steam edition of Space Engineers 2, then run the Windows x64 Setup file. Open <b>KrazyIvan's SE2 Controls</b> from Start. Setup includes the desktop runtime and prebuilt SE2 plugin. Leave <b>Create Desktop Icon</b> checked if you want a desktop shortcut. In <b>App Settings</b>, use <b>Add Desktop Shortcut</b> or <b>Remove Desktop Shortcut</b> to change your desktop immediately.",
])
y=block(y,"Update and back up profiles",[
    "Close the app and SE2 before updating. Run the newer Setup file over the same installation. When Setup finds profiles, keep the backup option checked and choose a destination or use the Documents default. Setup creates a dated subfolder with your saved profiles. Open a backup with <b>Load Saved Profile</b>.",
])
y=block(y,"Uninstall the app",[
    "In Start, search for <b>Uninstall KrazyIvan's SE2 Controls</b>, or use <b>Settings &gt; Apps &gt; Installed apps</b>. Uninstall removes the installed program and its shortcuts. Your profiles and backups stay in place.",
])
y=block(y,"Detecting switch positions",[
    "To learn a toggle or lever detent, start in a different position and move to the labeled position. A VIRPIL OFF center needs a virtual button from the manufacturer's toggle decoding before Windows can detect it.",
])
y=block(y,"Import bindings from another game",[
    "In <b>Profile Manager</b>, choose <b>Import Bindings from another game</b>. Select Star Citizen or Elite Dangerous, then choose a saved scheme or browse to its folder.",
    "Match each source device to an SE2 hardware slot. Use <b>Hardware setup</b> to select and identify the desired controller, then create and select the new profile. For each assigned slot, choose <b>Imported inputs</b>, detect each physical control, then save changes.",
    "The importer handles supported controller actions. Keyboard, mouse, and modifier combinations require separate setup.",
])
y=draw("If the app closes unexpectedly, look in <b>Documents &gt; SE2 Controls &gt; Crash Logs</b> for the newest report.",y-2)
finish(y)

y=header(3,"Set up your hardware","Choose a device, identify it, and save a portable profile.","hardware")
y=block(y,"1. Connect your controls",[
    "Use <b>Create New Profile</b> and enter a unique name to start with blank hardware and bindings.",
    "Open <b>Profile Manager</b> to check profiles for backup or deletion. Check one to rename. The Active column shows the profile applied to SE2.",
    "Connect the controllers and let Windows detect them. Open <b>Hardware setup</b> in the control station.",
    "Choose the peripheral type, brand, and model for each slot you use. Choose a photo or schematic view from the view dropdown. For sticks and throttles, check the grip and base views. Windows Inputs remains available for extra or firmware-specific inputs. Unused slots can be set to <b>None</b>.",
    "Use <b>Identify</b> and move one physical device. Repeat for each stick, especially when both have the same product name. A SEM connected through a VKB base can share that base's Windows device.",
    "The X52 and X52 Pro use one USB device for stick and throttle. Choose the combined HOTAS entry and detect controls on either half. For the X55 and X56, identify the stick and throttle individually.",
])
y=block(y,"2. Confirm the controls",[
    "Select the device and photo angle. Open the grip, trigger, opposite-side, or base view as appropriate. Click <b>Detect input</b>, then push, turn, or move only the intended control.",
    "Windows IDs can differ with hardware, firmware, or encoder modes. Use <b>Forget detected input</b> if a photo callout learned the wrong input, then detect the intended control.",
    "In <b>Windows inputs</b>, use <b>Detect new input</b> for an axis, button, or individual hat direction. Use <b>Detect axis direction</b> to bind movement in one direction as a press. Xbox-mode triggers may share an axis.",
])
y=block(y,"3. Save the setup",[
    "<b>Save Changes</b> saves assignments, hardware, and tracking settings to the selected profile and applies them in SE2. <b>Save Profile As</b> saves a new portable <b>.se2controls</b> copy.",
    "The active profile is selected when the app opens. Choose another profile from the dropdown or use <b>Load Saved Profile</b> to activate it. On another PC, use <b>Identify</b> again and save before playing.",
])
finish(y)

y=header(4,"Assign your controls","Search, clear, and tune buttons, axes, and hats.","bindings")
y=block(y,"Buttons and keyboard",[
    "Select a button callout or a key on the keyboard view. Type part of an action name in a binding dropdown, for example <b>parking brake</b> or <b>Tobii</b>, then pick the result.",
    "Assign a <b>Single press</b>, a <b>Double press</b>, or both. With both assigned, a single press waits up to 350 ms so a double press doesn't trigger both actions.",
    "<b>Clear</b> removes a press assignment. <b>Forget detected input</b> clears the callout's learned input.",
    "Select a detected button or POV direction, then choose <b>Send keyboard shortcut</b>. Record a key with optional Ctrl, Shift, or Alt for a single or double press. Review any overlaps, then click <b>Save Changes</b>. Keep SE2 Controls open while playing.",
])
y=block(y,"Analog axes",[
    "Select a stick axis and choose its function. Use <b>Reverse axis</b> for the appropriate function. A shared axis can have different reversal settings for ship yaw and rover steering.",
    "The selected-control panel also offers deadzone and response curve. Center both sticks after applying changes.",
])
y=block(y,"Hats",[
    "Use <b>SE2 bindings</b> beside Cockpit mode to browse in-game controls and copy assignment names. Assign <b>Camera Distance: Zoom in</b> and <b>Zoom out</b> to buttons for third-person zoom.",
    "Under <b>Individual direction bindings</b>, detect a direction and choose its function. Detect center click separately for single- and double-press actions.",
    "Choose <b>Whole hat / third-person orbit</b> to move the camera around the ship. Learn one POV direction, or learn the cardinal directions separately if the hat reports individual buttons. The center click stays independent.",
])
y=block(y,"Apply changes",[
    "Click <b>Save Changes</b>. Assignments reload while the updated plugin runs. Restart SE2 after replacing the game plugin.",
])
finish(y)

y=header(5,"Tobii and launch","Verify the tracking source before testing camera movement.","tobii")
y=block(y,"Direct Tobii",[
    "Calibrate Eye Tracker 5 with Tobii Experience, or Tracker 6 with Game Hub 5.0 or later. Keep Tobii Game Hub installed for its runtime. In <b>Eye Tracker Setup</b>, select <b>Direct Tobii</b> and click <b>Start feed test</b>. Turn your head and look for changing yaw and pitch.",
    "Stop the feed test before launching SE2. Direct mode uses the installed Tobii runtime. If it attaches but no pose values appear, use the OpenTrack setup below.",
    "For TrackIR, use the <a href='https://www.trackir.com/downloads/' color='#00667D'><u>official software download</u></a>. NaturalPoint requires the TrackIR app to be running before starting the game. SE2OCS does not yet receive TrackIR data.",
])
y=block(y,"Camera settings and shortcuts",[
    "Check <b>Enable head-tracking freelook</b> and choose Ship, In Vehicle, On Foot, or All. <b>Apply tracking now</b> updates the active profile. <b>Use settings in this profile</b> keeps them in the profile you are editing until you save it.",
    "Under <b>Centered dead zone</b>, set left, right, up, and down in degrees. The shaded area in the crosshair holds the view at center. A feed test shows the live head position as a dot.",
    "Use the sliders or type an angle and press <b>Enter</b>. <b>Lock left / right</b> and <b>Lock up / down</b> mirror edits within the selected pair.",
    "Bind <b>Head tracking Recenter</b> and <b>Toggle on/off</b> as single or double presses. For example, detect the physical left-base F1 button and assign recenter to single press and toggle to double press.",
])
y=block(y,"Launch and verify",[
    "Close any old SE2 session, then click <b>Launch / Space Engineers 2</b>. Use a disposable single-player world for the first test.",
    "With sticks centered, turn your head and confirm the camera moves independently of vehicle steering. For whole-hat orbit, switch a ship to third-person and hold a hat direction. The hat orbit is a separate camera control.",
])
finish(y)
y=header(6,"Set up OpenTrack","Use this path if you want to receive tracking over local UDP.","opentrack")
y=block(y,"OpenTrack fallback",[
    "1. Download the Windows installer from <a href='https://github.com/opentrack/opentrack/releases' color='#00667D'><u>official OpenTrack releases</u></a> and open OpenTrack. Under <b>Input</b>, choose <b>Tobii Eye Tracker</b>.",
    "2. Under <b>Output</b>, choose <b>UDP over network</b>. Click the gear beside Output and enter host <b>127.0.0.1</b> and port <b>4242</b>. See the <a href='https://github.com/opentrack/opentrack/wiki/UDP-Protocol' color='#00667D'><u>OpenTrack UDP guide</u></a>.",
    "3. Click <b>Start</b> in OpenTrack. In the control station's <b>Eye Tracker Setup</b>, choose <b>OpenTrack UDP</b>, enter the same port, and start the feed test. Turn your head and look for changing yaw and pitch.",
    "4. Stop the feed test, save the active profile, and keep OpenTrack running while you play. The <a href='https://help.tobii.com/hc/en-us/articles/28217654574865-How-to-do-Opentrack-setup-for-Tobii-Game-Hub' color='#00667D'><u>Tobii Game Hub guide</u></a> describes a different setup for supported games.",
])
y=block(y,"If the feed test is waiting",[
    "Check that the OpenTrack preview moves, that the UDP destination is localhost, and that the port numbers match. In this setup OpenTrack sends the feed. The control station listens for it.",
    "If the test reports that the port is already in use, stop or close the other receiving app or game, then test again.",
])
finish(y)
y=header(7,"Flight MFDs","Four independent windows share one cockpit telemetry feed.","mfd")
y=block(y,"Open and arrange your displays",[
    "Select <b>Flight MFDs</b> below the Operator's Manual button. Check Show for any display, or use <b>Show All MFDs</b> and <b>Hide All MFDs</b> to control all four together. Drag the title area or resize from the edge. Set opacity and Always on top separately for each window.",
    "Use each window's page buttons to show Damage, Cargo, Systems, or Radar. Windows can show different pages or the same page. The active profile remembers each window's visibility, page, position, size, opacity, Always on top, and radar range automatically.",
])
y=block(y,"Read the cockpit feed",[
    "Use <b>Launch Space Engineers 2</b> to start Steam with the control and telemetry plugins. You can open and close displays before launch or during flight. The display shows whether it is waiting for the game, telemetry, or a cockpit.",
    "Radar triangles show friendly contacts in green, neutral or unknown contacts in white, and hostile contacts in red. Ore deposits appear as burnt-orange rings. Uncheck Friendly, Neutral, Hostile, or Ore to hide that group on this MFD. A line from the triangle to the plane shows height. Use the range controls from 500 m to 5 km. The footer shows cockpit world X, Y, and Z.",
])
y=block(y,"Assign MFD shortcuts",[
    "In Flight MFDs, choose <b>MFD bindings</b>, then select the window and action. Capture a keyboard shortcut, controller button, or controller button combination. Review any overlaps, clear unwanted assignments, then choose <b>Save Changes</b> in the main window.",
    "Shortcuts fire once per press while the game has focus. Each action targets the display you selected. Existing flight assignments remain active when a shortcut overlaps them.",
])
finish(y)
page.save()
(root / "Operator's Manual.version").write_text(version + "\n", encoding="utf-8")






