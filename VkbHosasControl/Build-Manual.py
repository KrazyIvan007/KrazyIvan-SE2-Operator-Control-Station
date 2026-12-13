from pathlib import Path
from html import escape
import os
from xml.etree import ElementTree
from reportlab.lib import colors
from reportlab.lib.enums import TA_LEFT
from reportlab.lib.styles import ParagraphStyle
from reportlab.platypus import Paragraph
from reportlab.pdfgen import canvas
from reportlab.lib.utils import ImageReader

root = Path(__file__).resolve().parent
version = os.environ.get("SE2OCS_MANUAL_VERSION") or ElementTree.parse(root.parent / "OcsVersion.props").findtext(".//Version")
playtest = os.environ.get("SE2OCS_MANUAL_PLAYTEST") == "1"
if not version:
    raise ValueError("Missing app release version")
output = Path(os.environ.get("SE2OCS_MANUAL_OUTPUT", root))
output.mkdir(parents=True, exist_ok=True)
pdf = output / "Operator's Manual.pdf"
page = canvas.Canvas(str(pdf), pagesize=(612, 792))
edition_name = "SE2OCS Multiplayer Playtest" if playtest else "KrazyIvan's SE2 Operator Control Station"
page.setTitle(f"{edition_name} - Operator's Manual v{version}")
page.setAuthor("KrazyIvan's SE2 Operator Control Station")
ink = colors.HexColor("#172535")
muted = colors.HexColor("#41566C")
accent = colors.HexColor("#00667D")
paper = colors.HexColor("#EAF4F8")
styles = {
    "section": ParagraphStyle("section", fontName="Helvetica-Bold", fontSize=15, leading=18, textColor=ink),
    "body": ParagraphStyle("body", fontName="Helvetica", fontSize=11, leading=16, textColor=muted, alignment=TA_LEFT),
    "roadmap-title": ParagraphStyle("roadmap-title", fontName="Helvetica-Bold", fontSize=12, leading=15, textColor=ink),
    "roadmap-body": ParagraphStyle("roadmap-body", fontName="Helvetica", fontSize=10, leading=13, textColor=muted),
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
    page.drawString(48, 757, edition_name.upper())
    page.drawRightString(564, 757, f"OPERATOR'S MANUAL  /  v{version}")
    page.setFillColor(colors.white)
    title_font = "Helvetica-Bold"
    title_size = min(30, 365 * 30 / page.stringWidth(title, title_font, 30))
    page.setFont(title_font, title_size)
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
    page.drawRightString(564,31,f"{number:02d} / 21")
    return 630

def finish(y):
    if y < 62:
        raise ValueError("Manual page overflow")
    page.showPage()

def contents_row(y, index, title, summary, anchor, number):
    page.setFillColor(paper)
    page.roundRect(48, y-49, 516, 47, 7, fill=1, stroke=0)
    page.setFillColor(accent)
    page.setFont("Helvetica-Bold", 11)
    page.drawString(62,y-20,index)
    page.drawRightString(548,y-20,f"{number:02d}")
    page.setFillColor(ink)
    page.setFont("Helvetica-Bold", 14)
    page.drawString(98,y-20,title)
    draw(summary,y-26,left=98,width=424)
    page.linkRect("",anchor,(48,y-49,564,y-2),relative=0,thickness=0)
    return y-51

def frame(x, bottom, width, height):
    page.setFillColor(colors.HexColor("#142534"))
    page.roundRect(x, bottom, width, height, 6, fill=1, stroke=0)


def control(label, x, y, width, height, selected=False):
    page.setFillColor(colors.HexColor("#226880") if selected else colors.HexColor("#294354"))
    page.roundRect(x, y, width, height, 4, fill=1, stroke=0)
    page.setFont("Helvetica-Bold", 9)
    page.setFillColor(colors.white)
    page.drawCentredString(x+width/2, y+(height-9)/2+2, label)


def pin(number, x, y):
    page.setFillColor(colors.HexColor("#8DE8FB"))
    page.setStrokeColor(ink)
    page.setLineWidth(1.3)
    page.circle(x, y, 8.4, fill=1, stroke=1)
    page.setFillColor(ink)
    page.setFont("Helvetica-Bold", 9)
    page.drawCentredString(x, y-3.2, str(number))


def example(name, y, width, height, pins, schematic, x=48, schematic_pins=None):
    bottom = y-height
    capture = root / "ManualImages" / (name+".jpg")
    frame(x, bottom, width, height)
    if capture.exists():
        page.drawImage(str(capture), x, bottom, width=width, height=height)
    else:
        schematic(x, bottom, width, height)
        pins = schematic_pins or pins
    for number, left, top in pins:
        pin(number,x+left*width,bottom+(1-top)*height)
    label = "App screenshot, cropped for clarity" if capture.exists() else "Illustrative layout"
    result = draw(label,y-height-5,left=x,width=width)
    return result-11


def numbered(y, entries):
    for number, text in enumerate(entries, 1):
        pin(number, 57, y-8)
        y = draw(text,y,left=77,width=487)-10
    return y


def main_actions(x, y, width, height):
    control("Launch Space Engineers 2", x+12, y+height-64, width-24, 48, True)
    labels = ["Patch Notes", "Operator's Manual", "App Settings"]
    for index, label in enumerate(labels):
        w = (width-40)/3
        control(label, x+12+index*(w+8), y+height-99, w, 25)
    half = (width-32)/2
    control("MFD Setup and Options", x+12, y+65, half, 24, True)
    control("Grid Management", x+20+half, y+65, half, 24)
    control("Input Test", x+12, y+36, width-24, 23)
    control("SE2 Native Bindings Reference", x+12, y+7, width-24, 23)


def main_toolbar(x, y, width, height):
    labels = ["Hardware setup", "Add Custom Hardware", "Eye Tracker Setup", "Cockpit mode"]
    for index, label in enumerate(labels):
        w = (width-25)/4
        control(label, x+5+index*(w+5), y+3, w, height-6)


def bindings_lookup(x, y, width, height):
    control("Control section", x+15, y+height-42, 110, 20)
    control("Search", x+155, y+height-42, 100, 20)
    control("Refresh from SE2", x+275, y+height-42, 108, 20, True)
    control("In-game action", x+15, y+height-74, 150, 20)
    control("Keyboard", x+177, y+height-74, 95, 20)
    control("Stick assignment name", x+285, y+height-74, 200, 20)
    page.setFillColor(colors.white)
    page.setFont("Helvetica", 9)
    for index, (action, key, assignment) in enumerate([
        ("Move Forward", "W", "SE2 / MoveForward"),
        ("Move Left", "A", "SE2 / MoveLeft"),
        ("Dampeners On / Off", "Z", "SE2 / ToggleDampeners"),
    ]):
        row = y+height-91-index*14
        for px, text in [(x+20,action),(x+185,key),(x+291,assignment)]:
            page.drawString(px, row, text)


def tracking_setup(x, y, width, height):
    control("Tracking hardware", x+14, y+height-42, width-28, 23)
    control("Start feed test", x+width*.56, y+height-82, width*.36, 23, True)
    control("Tracking source", x+15, y+height-111, width-30, 23)
    control("Enable head-tracking freelook", x+15, y+height-150, width-30, 23)
    control("Ship  /  In Vehicle  /  On Foot  /  All", x+15, y+12, width-30, 23)


def wizard_flow(y):
    labels = ["Choose the action", "Capture the input", "Review and save"]
    for index, label in enumerate(labels):
        x = 48+index*174
        control(label,x,y-38,164,26,index==0)
        pin(index+1, x+12, y-12)
    return y-54


def custom_hardware(x, y, width, height):
    page.setFont("Helvetica-Bold", 15)
    page.setFillColor(colors.HexColor("#8DE8FB"))
    page.drawString(x+15,y+height-24,"Add custom hardware")
    control("Model name  /  Flight Stick", x+16, y+height-58, width-32, 22)
    control("Windows input", x+16, y+height-95, 98, 22)
    control("Label", x+121, y+height-95, 110, 22)
    control("Choose photo", x+245, y+height-95, 108, 22)
    control("Clear placement", x+362, y+height-95, 126, 22)
    page.setFillColor(colors.white)
    page.setFont("Helvetica", 9)
    for index, (input_name, label) in enumerate([("Button 1","Trigger"),("Axis X","Roll"),("POV 1","View")]):
        row_y=y+height-119-index*24
        page.drawString(x+22,row_y,input_name)
        page.drawString(x+130,row_y,label)
    page.setFillColor(colors.HexColor("#0E1B27"))
    page.rect(x+245,y+47,width-261,height-149,fill=1,stroke=0)
    page.setFillColor(colors.white)
    page.drawCentredString(x+370,y+121,"Optional hardware photo")
    control("Create hardware", x+width-149, y+12, 133, 23, True)


def radar_example(y):
    x, width, height = 48, 516, 210
    bottom = y-height
    frame(x,bottom,width,height)
    labels = ["Damage", "Cargo", "Systems", "Combat", "Mining", "Radar"]
    for index,label in enumerate(labels):
        control(label,x+8+index*84,y-34,78,23,label=="Radar")
    page.setFont("Helvetica",9)
    page.setFillColor(colors.white)
    page.drawString(x+16,y-52,"Friendly     Neutral     Hostile (always on)     Ore")
    page.setFont("Helvetica",8)
    page.drawString(x+16,y-66,"Details        Details      Details")
    cx, cy = x+width/2, bottom+90
    page.setStrokeColor(colors.HexColor("#378092"))
    for rx, ry in [(168,55),(112,37),(56,19)]:
        page.ellipse(cx-rx,cy-ry,cx+rx,cy+ry,fill=0,stroke=1)
    page.setFillColor(colors.HexColor("#78E5A1"))
    contact = page.beginPath()
    contact.moveTo(cx+55,cy+30)
    contact.lineTo(cx+49,cy+19)
    contact.lineTo(cx+61,cy+19)
    contact.close()
    page.drawPath(contact,fill=1,stroke=0)
    page.setFont("Helvetica",9)
    page.drawString(cx+67,cy+19,"Courier  /  Small-Sh")
    page.setStrokeColor(colors.HexColor("#FFAC6A"))
    ore = page.beginPath()
    ore.moveTo(cx-81,cy-14)
    for dx,dy in [(-78,-9),(-75,-11),(-71,-8),(-69,-15),(-73,-18),(-77,-17)]:
        ore.lineTo(cx+dx,cy+dy)
    ore.close()
    page.drawPath(ore,fill=0,stroke=1)
    page.setFillColor(colors.white)
    page.drawString(x+16,bottom+25,"X 125.0    Y 340.0    Z -60.0")
    page.drawString(x+16,bottom+12,"Above Ground Level  95 m")
    page.drawRightString(x+width-14,bottom+13,"St Static   Sh Ship")
    for number, px, py in [(1,x+width-21,y-22),(2,x+252,y-55),(3,cx+45,cy+41),(4,x+174,bottom+17)]:
        pin(number,px,py)
    return draw("Illustrative radar with sample readings",bottom-5)-11


y=header(1,"Operator's Manual","Controller mapping, saved profiles, and cockpit tracking.", "contents")
y=draw("Table of contents",y,"section")-14
y=contents_row(y,"01","Install or update on Windows","Add the app to Start and back up profiles during updates.","install",2)
y=contents_row(y,"02","Set up your hardware","Identify sticks and panels, then save and restore hardware profiles.","hardware",3)
y=contents_row(y,"03","Assign your controls","Tune buttons, axes, and hats. See binding imports on page 18.","bindings",4)
y=contents_row(y,"04","Tobii and launch","Choose tracking contexts and test camera movement in SE2.","tobii",5)
y=contents_row(y,"05","Set up OpenTrack","Troubleshoot tracking and configure the local UDP fallback.","opentrack",6)
y=contents_row(y,"06","Flight MFDs","Arrange displays and shortcuts. See Landing Assist on page 16.","mfd",7)
y=contents_row(y,"07","Cargo, Systems, and Damage","Read storage, flight performance, and block condition.","mfd-systems",8)
y=contents_row(y,"08","Combat, Mining, and Radar","Read ammunition, drill status, and contact details.","mfd-contacts",9)
y=contents_row(y,"09","Visual walkthrough","App controls, tracking, MFDs, and custom hardware.","visuals",10)
y=contents_row(y,"10","Grid Management","Find equipment and see Grid Cargo Manager on page 17.","grid-control",15)
y=draw("<a href='#mfd-navigation' color='#00667D'><u>Boost, Radio, and GPS</u></a> · <a href='#landing-assist' color='#00667D'><u>Landing Assist</u></a> · <a href='#cargo-manager' color='#00667D'><u>Grid Cargo Manager</u></a> · <a href='#import-bindings' color='#00667D'><u>Binding imports and switches</u></a> · <a href='#roadmap' color='#00667D'><u>Roadmap</u></a>", y-6)
finish(y)

y=header(2,"Install or update","Set up the app, keep your profiles, and choose how to launch SE2.","install")
y=block(y,"Install from Setup",[
    "Install <b>Space Engineers 2 Playtest</b> from Steam, then run the <b>SE2OCS Multiplayer Playtest</b> Setup file. Open the same name from Start and look for the gold orbit icon. The installer can sit alongside regular OCS and uses the same saved profiles."
    if playtest else
    "Install the Steam edition of Space Engineers 2, then run the Windows x64 Setup file. Open <b>KrazyIvan's SE2 Controls</b> from Start. Setup includes the desktop runtime and prebuilt SE2 plugin. Leave <b>Create Desktop Icon</b> checked if you want a desktop shortcut. In <b>App Settings</b>, use <b>Add Desktop Shortcut</b> or <b>Remove Desktop Shortcut</b> to change your desktop immediately.",
])
y=block(y,"Update and back up profiles",[
    "Close the app and SE2 before updating. Run the newer Setup file over the same installation. When Setup finds profiles, keep the backup option checked and choose a destination or use the Documents default. Setup creates a dated subfolder with your saved profiles. Open a backup with <b>Load Saved Profile</b>.",

])
y=block(y,"Uninstall the app",[
    "In Start, search for <b>Uninstall SE2OCS Multiplayer Playtest</b>, or use <b>Settings &gt; Apps &gt; Installed apps</b>. This removes the Playtest edition and its shortcuts. Your shared profiles and backups stay in place."
    if playtest else
    "In Start, search for <b>Uninstall KrazyIvan's SE2 Controls</b>, or use <b>Settings &gt; Apps &gt; Installed apps</b>. Uninstall removes the installed program and its shortcuts. Your profiles and backups stay in place.",
])
if not playtest:
    y=draw("With the SE2PL wrapper set in Steam Launch Options, click <b>Launch through SE2PL</b> to use the loader's selected plugins. The combined test plugin can also open the installed desktop app when you launch directly from SE2PL.",y-2)
y=block(y,"Saved profile warning",[
    "If a profile cannot load, choose <b>Show compatibility details</b> to see the file path and the reason. SE2OCS preserves the affected file.",
])

if playtest:
    y=block(y,"Playtest compatibility",[
        "This release targets Steam Playtest build <b>4.2.0.1559</b>. Use <b>Launch Multiplayer Play Test</b> in OCS to load its matching plugin. If Steam updates the playtest, OCS will ask for a compatible plugin before launching.",
        "Use SE2's native GPS panel for GPS changes. Grid Management still needs verification in hosted and joined sessions. For a test report, include the SE2 build, whether you hosted or joined, the block or tool you tried, and what happened.",
    ])
else:
    y=block(y,"Local SE2PL testing",[
        "For SE2PL testing, install this build and add <b>SE2PL\\SE2OCS.dll</b> from the app installation folder. The default base folder is <b>%LOCALAPPDATA%\\Programs\\KrazyIvan\\SE2 Controls</b>. Enable the new combined entry and disable prior OCS plugin entries. Keep its bundled Harmony dependency in the same folder.",
    ])
finish(y)

y=header(3,"Set up your hardware","Choose a device, identify it, and save a portable profile.","hardware")
y=block(y,"1. Connect your controls",[
    "Use <b>Create New Profile</b> and enter a unique name to start with blank hardware and bindings.",
    "Open <b>Profile Manager</b> to check profiles for backup or deletion. Check one to rename. The Active column shows the profile applied to SE2.",
    "Connect the controllers and let Windows detect them. Open <b>Hardware setup</b> in the control station.",
    "Choose a type, brand, and model for each slot. Sticks and throttles have grip and base views. Use Windows Inputs for extra inputs, <b>None</b> for unused slots, or <a href='#visual-custom' color='#00667D'><u>Add custom hardware</u></a> for an unlisted controller.",
    "Use <b>Identify</b> and move one device. Repeat for each stick, then click <b>Save hardware setup</b> to apply the Windows IDs. A SEM connected through a VKB base can share that base's Windows device.",
    "The X52 and X52 Pro use one USB device for stick and throttle. Choose the combined HOTAS entry and detect controls on either half. For the X55 and X56, identify the stick and throttle individually.",
])
y=block(y,"2. Confirm the controls",[
    "Select the device and photo angle. Open the grip, trigger, opposite-side, or base view as appropriate. Click <b>Detect input</b>, then push, turn, or move only the intended control.",
    "Windows IDs can differ with hardware, firmware, or encoder modes. Use <b>Forget detected input</b> to clear an incorrect mapping. With the sticks at rest, turn on <b>Input Test</b> on the <b>Keybindings</b> screen. Red labels show detected controls as you move or press them.",
    "In <b>Windows inputs</b>, choose <b>Detect new input</b> for an axis, button, or hat direction. <b>Detect axis direction</b> binds movement as a press. Xbox-mode triggers can share an axis.",
])
y=block(y,"3. Save the setup",[
    "<b>Save Changes</b> saves assignments, hardware, and tracking settings to the selected profile and applies them in SE2. <b>Save Profile As</b> saves a new portable <b>.se2controls</b> copy.",
    "Use <b>Load Saved Profile</b> to activate a profile. On a new PC, choose <b>Match controllers</b> and identify each device in its saved slot to keep its bindings. SE2 reloads the active profile automatically.",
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
    "Use <b>SE2 Native Bindings Reference</b> to look up assignment names. For third-person zoom, bind <b>Camera Distance: Zoom in</b> and <b>Zoom out</b>.",
    "Under <b>Individual direction bindings</b>, detect a direction and choose its function. Detect center click separately for single- and double-press actions.",
    "Choose <b>Whole hat / third-person orbit</b>. In <b>Orbit Settings</b>, select automatic POV diagonals, learned directions, or two analog axes. Detect both axes separately for analog orbit. You can reverse either direction, adjust speed and dead zone, and bind the center click separately.",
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
    "With sticks centered, turn your head and confirm the camera moves independently of steering. In third person, hold a whole-hat orbit direction to rotate the camera while keeping the selected zoom distance.",
])

finish(y)
y=header(6,"Tracking troubleshooting and OpenTrack","Use this path if you want to receive tracking over local UDP.","opentrack")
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
y=block(y,"Eye tracker setup",[
    "Use <b>Get or update Tobii Game Hub</b> if Direct Tobii cannot use the runtime. Select <b>TrackIR 5</b> for the official TrackIR software link. The eye tracker reset binding also recenters Alt-mouse freelook and keeps third-person zoom distance.",
])

finish(y)
y=header(7,"Flight MFDs","Four independent windows share one cockpit telemetry feed.","mfd")
y=block(y,"Open and arrange your displays",[
    "Select <b>MFD Setup and Options</b>. Check Show for any display or use <b>Show All MFDs</b>. Drag the title area or resize from the edge. Open modeless OCS windows restore their positions at startup, and each MFD retains its seat layout.",
    "Choose a page on each display. One page can appear on multiple displays. The active profile automatically saves a separate setup for each seat, including display visibility, pages, position, size, opacity, Always on top, filters, expanded rows, and scroll positions. Re-enter that seat with the same profile to restore it.",
])
y=block(y,"Read the cockpit feed",[
    "Use <b>Launch Space Engineers 2</b> to start Steam with the control and telemetry plugins. You can open and close displays before launch or during flight. The displays report whether they are waiting for the game, telemetry, or a cockpit.",
    "Cargo, Systems block lists, Damage, Combat, and Mining reflect the current cockpit's grid. Cargo has a separate <b>Connected Grids</b> section for direct, locked connectors. See <a href='#landing-assist' color='#00667D'><u>Landing Assist</u></a> for approach and alignment guidance. Unavailable readings may show <b>N/A</b>.",
])
y=block(y,"Assign MFD shortcuts",[
    "In <b>MFD Setup and Options</b>, choose <b>MFD bindings</b>, then select the window and action. Capture a keyboard shortcut, controller button, or controller button combination. Review any overlaps, clear unwanted assignments, then choose <b>Save Changes</b> on Keybindings or in the sidebar.",
    "Shortcuts fire once per press while the game has focus. Each action targets the display you selected. Existing flight assignments remain active when a shortcut overlaps them.",
])
y=block(y,"Place the page buttons",[
    "Open <b>MFD Setup and Options</b> to place page buttons on any edge or on both sides. Scroll the top or bottom row when it runs out of room. Layouts are saved by seat.",
])
finish(y)

y=header(8,"Cargo, Systems, and Damage","Read storage, flight performance, and block condition.","mfd-systems")
y=block(y,"Cargo",[
    "Use Cargo, Drills, Connectors, Ejectors, Weapons, Personal, and Other to filter the list. Block rows start collapsed. Dedicated cargo containers appear first, largest capacity first. Expand a row to see its contents. Cargo, drills, connectors, ejectors, and similar transfer inventories contribute to the capacity bar. Personal and weapon storage can appear as individual entries with their contents excluded from the total. Batteries, engines, and tanks stay out of the cargo list.",
    "The capacity bar covers eligible inventories on the active grid. Hiding a row leaves the capacity bar unchanged. <b>Connected Grids</b> shows directly connected grids while their connectors are locked. Transfer readings show exact verified flows where available and <b>N/A</b> otherwise. These separate rows do not add to the capacity bar.",
])
y=block(y,"Systems",[
    "Check mass, gravity, estimated stopping distance, and lift capability when the game provides the required readings. <b>Mass OK</b> shows that usable thrust can hold the ship at its present attitude. An insufficient-lift reading can clear when you change attitude or regain thrust. A crash warning requires a predicted inability to arrest a descent before terrain.",
    "Battery and hydrogen time-to-empty estimates depend on recent net drain. The selected game speed unit is used when verified. Mass and distance remain metric when no verified unit selection is available.",
    "Expand Landing Gear, Connectors, Rotors, Hinges, and Pistons to see the individual blocks. Rotor and hinge angles use degrees, and piston extension uses meters. Antenna and dampener states appear when available. Power, motion, lock, and attachment are separate states.",
])
y=block(y,"Damage",[
    "Top and side silhouettes show block condition at higher detail. Amber cells mark damaged areas. Red cells mark recently missing areas. Use the damaged-block list to see details that overlap in the projections.",
])
finish(y)

y=header(9,"Combat, Mining, and Radar","Read ammunition, drill status, and contact details.","mfd-contacts")
y=block(y,"Combat",[
    "Expand <b>Weapons</b> to see ammunition. <b>Loaded Ammo</b> is the ammunition in the active magazine. <b>Reserve Ammo</b> is ammunition stored in that weapon. <b>Connected Cargo Ammo</b> counts compatible ammunition the weapon can verify it can reach through conveyors on the active grid. Unavailable values show <b>N/A</b>.",
    "The target readout offers <b>Crosshair</b>, <b>Ship Forward</b>, and <b>Off</b>. Adjust the full scan from 5° to 45° in 5° steps. Idle weapons appear white, and confirmed firing appears red. Orange <b>Ammo Depleted</b> means both loaded and reserve ammo are confirmed empty.",
])
y=block(y,"Mining",[
    "The cargo bar shows bulk fill and ore mass by type on the active grid. Below it, idle drills appear white and running drills appear red. Confirmed collection shows <b>Collecting</b> or <b>Not Collecting</b>.",
])
y=block(y,"Radar",[
    "Default grid colors are green for friendly, white for neutral or unknown, and red for hostile. Ore uses jagged burnt-orange markers. Detected hostiles and locked targets stay visible within the selected range. Locks are yellow or bright pink with an observed seated player. Unlocked contacts with an observed seated player are bright purple.",
    "Turn on <b>Details</b> to show available names and sizes. Based on longest dimension, <b>Small</b> is under 26 m, <b>Medium</b> is 26 m to under 90 m, and <b>Large</b> is 90 m or more. <b>St</b> marks static grids and <b>Sh</b> marks mobile grids.",
    "The range controls cover 100 m to 20 km, including 10 km and 20 km presets. Contacts appear as SE2 makes them available. Stems show height relative to the ship. The footer shows coordinates, <b>Above Ground Level</b>, <b>Planet</b>, and <b>Sector</b> when available.",
])
y=block(y,"Radar Options",[
    "Open <b>MFD Setup and Options &gt; Radar Options</b> to edit colors and rates. Discovery defaults to 3 searches per second (1–5), and tracking defaults to 15 updates per second (4–20). Select <b>Apply Options</b> to save.",
])

finish(y)
y=header(10,"Home and Keybindings","Launch SE2 and open the tools you need from Home.","visuals")
capture = root / "ManualImages" / ("home-playtest.png" if playtest else "home-dashboard.png")
if capture.exists():
    screenshot = ImageReader(str(capture))
    image_width, image_height = screenshot.getSize()
    width = 516
    height = min(350, width * image_height / image_width)
    page.drawImage(screenshot, 48, y-height, width=width, height=height, preserveAspectRatio=True, anchor="c")
    y -= height + 17
y=block(y,"From Home",[
    "Choose <b>Launch Space Engineers 2</b>, then <b>Launch Single Player</b> or <b>Launch Multiplayer Play Test</b>. The playtest requires its separate Steam install. <b>Launch through SE2PL</b> opens the regular game through the loader."
    if playtest else "Choose <b>Launch Space Engineers 2</b>, then <b>Launch Single Player</b> or <b>Launch Multiplayer Play Test</b>. Install the edition you want in Steam. Both options use the same OCS profiles and load the matching plugin. <b>Launch through SE2PL</b> opens the regular game through the loader.",
])
y=block(y,"Edit and save a profile",[
    "Open <b>Keybindings</b> to map controllers, import bindings, and manage profiles. Choose <b>Save Changes</b> there or use the sidebar button that appears when profile edits are pending.",
])
if not playtest:
    y=draw("Play Test build <b>4.2.0.1559</b> is supported. Test Grid Management from a control seat. If OCS cannot access the server simulation, use SE2's terminal.", y)
finish(y)

y=header(11,"Look up and test inputs","Use the action list to find assignment names and verify tracking.","visual-input")
y=draw("SE2 binding lookup",y,"section")-7
y=example("binding-lookup",y,516,132,[(1,.47,.28),(2,.91,.43)],bindings_lookup)
y=numbered(y,[
    "<b>Search</b> for a control name or narrow the list by control section.",
    "Use the <b>Stick assignment name</b> column to find the same action in a device binding dropdown.",
])
y=draw("Eye Tracker Setup",y,"section")-7
y=example("tracking-setup",y,242,177,[(1,.91,.51),(2,.04,.72),(3,.79,.94)],tracking_setup)
y=numbered(y,[
    "<b>Start feed test</b> verifies that motion reaches the app. Stop the test before launching SE2.",
    "Select <b>Tracking source</b> for your installed runtime.",
    "Choose where freelook applies and then save your profile.",
])
finish(y)

y=header(12,"Use the MFD screens","Find the display controls and identify radar contact details.","visual-mfd")
y=radar_example(y)
y=numbered(y,[
    "Choose the page on this MFD. Each window has its own page and settings.",
    "Filter contact types and enable optional details for each grid relationship.",
    "A named grid can show its size and static or ship suffix where the feed provides this information.",
    "World coordinates and available readings for Above Ground Level, Planet, Sector, and System are listed below the plane.",
])
y=draw("Custom MFD shortcut workflow",y,"section")-7
y=wizard_flow(y)
y=draw("Open <b>MFD Setup and Options &gt; MFD bindings</b>. Choose the display and action, record the input, review any conflicts, then choose <b>Save Changes</b> on Keybindings or in the sidebar.",y)
finish(y)

y=header(13,"Add custom hardware","Create a named layout for a controller that Windows can detect.","visual-custom")
y=draw("Connect the controller. In the toolbar, choose <b>Add Custom Hardware</b>, select the destination slot and Windows controller, then choose <b>Set up device</b>.",y)-10
y=example("custom-hardware",y,496,285,[(1,.91,.043),(2,.260,.28),(3,.618,.242),(4,.845,.911)],custom_hardware,schematic_pins=[(1,.86,.13),(2,.40,.38),(3,.697,.28),(4,.73,.92)])
y=numbered(y,[
    "Give the layout a <b>Model name</b> so you can identify it in your profile.",
    "Review detected buttons, axes, and POV hats. Double-click a <b>Label</b> to rename it.",
    "Optionally choose a photo. Select an input row, then click that control in the photo to place its callout.",
    "Choose <b>Create hardware</b>, then <b>Save Changes</b> in the control station.",
])
y=block(y,"Reuse the layout",[
    "Use <b>Export layout</b> and <b>Import layout</b> in Add Custom Hardware to share a <b>.se2device</b> file. The file carries labels, an optional photo, and callout positions. Pair the controller and set its bindings on the receiving PC.",
])
finish(y)

y=header(14,"Boost, Radio, and GPS","Use reserve thrust and follow contacts and waypoints.","mfd-navigation")
y=block(y,"Boost",[
    "In SE2, group your reserve thrusters under the exact name <b>Boost Thrusters</b>. Open <b>Boost</b> on an MFD, check <b>Enable Boosting thrusters</b>, and bind <b>Boost</b> to a peripheral. The same binding controls the jetpack on foot.",
    "While occupying a cockpit or control seat in a non-static grid, hold Boost while commanding translation. Reserve thrust follows throttle or stick position in each supported direction while Boost is held. Full reserve power requires full input.",
    "While enabled, SE2OCS keeps the grouped reserves off between boosts. Clear the checkbox to return those reserves to normal game control.",
])
y=block(y,"Radio and Radar",[
    "Turn on the ship antenna. Select multiple received frequencies individually or use <b>Select All Frequencies</b>. Checked broadcasts use bright-blue squares labeled with grid name and distance. <b>Add GPS Location</b> saves the broadcast's current position.",
    "Radar has independent Radio and GPS layer switches. Visible GPS waypoints use light-gray octagons. Frequency selections are saved by world in the active profile.",
])
y=block(y,"GPS",[
    "Use <b>GPS</b> to show, hide, rename, move, or delete personal waypoints in the loaded single-player save. Use <b>Show All in Game</b> or <b>Hide All in Game</b> for personal markers, or add a new point from your position or coordinates. Edits use the game's GPS records and appear in the native GPS list.",
    "Search by waypoint name or sector. Select one or more sectors, or choose <b>All</b> to clear the filters. The active profile remembers sector filters for each world.",
    "Group related markers and use the group controls to change their visibility together where SE2 permits editing. A matching group can show markers labeled <b>(Outside of Filter)</b>. <b>Info</b> shows the recorded creation date, sector, last visit within 5 km, and share status when available.",
    "<b>Send to Players</b> uses the native faction GPS list when available in the Multiplayer Playtest. The button is disabled in single-player.",
])
finish(y)

y=header(15,"Grid Control Panel","Manage equipment on the occupied grid in single-player.","grid-control")
y=block(y,"Find and select equipment",[
    "Open <b>Grid Management</b> from the main window while occupying a grid seat. Use the <b>Control Panel</b> tab for search, equipment settings, and group editing.",
    "Search or combine filters. <b>Clear Search</b> clears the text. <b>All</b> clears other filters. Click a group's arrow to show or hide its members. Ctrl-click or Shift-click selects multiple rows. Click a selected row again to deselect it. <b>Hide Components from Equip List</b> keeps members visible inside the group.",
    "The active profile remembers the last tab, search and category filters per grid, and group view per seat. <b>Reset View to Default</b> below the filters clears those view preferences for the current grid and seat. Equipment settings and group membership stay as set.",
])
y=block(y,"Change equipment settings",[
    "Select multiple components and choose <b>Bulk rename</b> to give them the same name. The ship map highlights your selection. The inspector can edit live settings shared by selected blocks.",
    "Controls vary by block. Mechanical blocks offer direct control velocity and motor tuning. Drills offer <b>Off</b>, <b>Mine</b>, and <b>Dig</b>. Welders and grinders offer <b>Tool active</b>. Sound blocks offer <b>Loop delay</b>. Eligible weapons offer <b>Reload</b> or <b>Continuous shooting</b>.",
    "Timed warheads offer <b>Armed</b>, <b>Countdown duration</b>, and <b>Start</b> or <b>Stop</b> when available.",
])
y=block(y,"Edit LCDs and programmable blocks",[
    "Select an LCD-equipped block and set <b>TextAndImage</b> to display text or images. Each surface has its own font size, padding, alignment, colors, and image rotation interval.",
    "Select one programmable block to edit its script. Choose <b>Check</b> to compile, or use <b>Run</b>, <b>Debug</b>, and <b>Stop</b>. Compilation messages appear in the inspector.",
])
y=block(y,"Configure a block toolbar",[
    "Select one toolbar-equipped block and choose <b>Configure toolbar</b>. Choose the toolbar, page, and slot, then select a component or group and a supported action. Choose <b>Assign</b> to save it or <b>Clear slot</b> to remove it.",
])

finish(y)

y=header(16,"Landing Assist","Match your ship connector to a parking connector in a local single-player save.","landing-assist")
y=block(y,"Set up the display",[
    "While seated, open <b>Landing Assist</b> and set <b>Detection range</b> from 10 to 100 m in 10 m steps. The default is 50 m. The optional <b>Parking Connector</b> name filter matches that phrase anywhere in your connector's name. It applies only to connectors on your grid.",
])
y=block(y,"Read the scope",[
    "Move the red <b>Grid Connector</b> crosshair onto the fixed blue ship crosshair. The red ring tilts with the connector face, its brighter rim is nearer, and its tick marks the connector's top. Use the distance and pilot-axis bubbles to correct pitch, yaw, and roll. Aligned faces read 0 degrees.",
    "Positive angles are clockwise when viewed from the left for pitch, from above for yaw, and from the seat looking forward for roll. Yellow <b>[LOCKABLE]</b> means SE2 permits locking. Precise alignment merges the crosshairs in green with <b>Ready to Lock</b>. Both cues use the normal SE2 connector lock control.",
    "If no eligible connector is in range, the scope and bubbles clear and show <b>[NO PARKING CONNECTORS DETECTED]</b>.",
])
y=block(y,"Limit thrust on approach",[
    "Check <b>Enable Landing Thrust Limit Assist</b> to cap maneuvering thrust when an eligible connector is in range. Automatic gravity support continues, and the limit leaves Boost Thrusters at full power. Normal thrust returns outside the range or when you clear the checkbox.",
    "In <b>Landing Assist MFD Options</b>, enter a whole percentage from 1 to 100. The default is 5%. In <b>MFD Bindings</b>, assign <b>Toggle Landing Thrust Limit Assist</b> to an input.",
])
y=block(y,"Save settings",[
    "In <b>Landing Assist MFD Options</b>, set colors, choose 5 to 20 updates per second (default 10), or turn off the yellow <b>[LOCKABLE]</b> cue. Landing Assist settings are saved for this grid.",
])
finish(y)

y=header(17,"Grid Cargo Manager","Assign cargo storage rules in a local single-player save.","cargo-manager")
y=block(y,"Select and configure a container",[
    "While seated, choose your grid or an accessible docked grid, then select a container. <b>Rename Container</b> changes its in-game name. Choose categories or items, or use <b>Player Managed</b> for manual transfers only. OCS shows <b>Changes to Container Saved</b> after SE2 confirms an edit.",
    "The profile remembers the grid, container, and expanded categories. <b>Reset View to Default</b> restores the cargo view and keeps sorting settings and the Control Panel view.",
    "Green <b>Conveyors - OK</b> means the container has a conveyor connection. Red <b>No Conveyors Connected</b> means none was found. Item filters and disconnected connectors can block individual routes.",
])
y=block(y,"Start and stop sorting",[
    "<b>Enable Cargo Sorting on Grid</b> sorts between dedicated cargo containers, even with OCS closed or the seat empty. Reactor fuel, gas tanks, and cockpit inventories are excluded. <b>Disable Cargo Sorting on Grid</b> pauses that grid's rules and keeps assignments and quotas for later. An enabled docked grid can still use eligible containers on the disabled grid.",
])
y=block(y,"Set stocking quotas",[
    "Select a container with specific item or category assignments and click <b>Set Quota</b>. Enter a target in inventory units for each item or leave it blank for no target. With sorting enabled, OCS pulls available stock up to the target. A quota does not eject existing surplus. <b>All</b>, <b>None</b>, and <b>Player Managed</b> cannot use quotas.",
])
y=block(y,"None · Keep this container empty",[
    "<b>None</b> clears contents into matching storage first, then reachable unfiltered storage with room. Cargo stays put if no route or space is available. Use <b>None</b> for automated offloading after docking a mining ship to a receiving grid with a locked connector.",
])
y=block(y,"All · Normal cargo storage",[
    "All works like standard storage. OCS can push overflow into it and does not pull items into it. Normal conveyor pulls still work. In-game sorter filters and direction take priority over OCS routing.",
])
finish(y)
y=header(18,"Bindings and Ground Radar","Import a control scheme or view terrain under your ship.","import-bindings")
y=block(y,"Import bindings from another game",[
    "Beside <b>Add Custom Hardware</b>, click <b>Import Star Citizen / Elite Dangerous Bindings</b>. Choose a saved scheme, match the devices to OCS hardware slots, and create a profile. Use <b>Imported inputs</b> on each slot to detect controls, then save. Set up keyboard, mouse, and modifier combinations separately.",
])

y=block(y,"Clean Install",[
    "Select <b>Clean Install</b> in Setup to uninstall the registered OCS version and use a fresh application folder. Close OCS and SE2 first. Setup sets aside the old telemetry cache and the first launch archives the old workspace settings.",
    "Saved profiles and active bindings remain available. If the active bindings file is missing, OCS reopens the last-used saved profile, or uses the newest saved file if there is no last-used record.",
])
y=block(y,"Detecting switch positions",[
    "To learn a toggle or lever detent, start in a different position and move to the labeled position. A VIRPIL OFF center needs a virtual button from the manufacturer's toggle decoding before Windows can detect it.",
])
y=block(y,"Ground Radar",[
    "Open <b>Ground Radar</b> and select a detection range from 1 to 10 km. Higher settings cover more terrain. The 3D view overlays elevation contours on the heatmap and follows ship motion between updates. Above the selected range, the map fades into <b>[No Topography Detected]</b>.",
    "Ground Radar shares the Radar contact filters and excludes moving grids. Terrain sampling pauses while no desktop MFD shows the page.",
    "A red <b>Possible cave / tunnel</b> marker identifies a candidate opening based on terrain and voxel probes. These markers are hints for visual inspection.",
])

finish(y)
y=header(19,"Player and Power Management","Review activity in the save and monitor grid resources.","management")
y=block(y,"Player Management",[
    "Open <b>Player Management</b> on the Home sidebar. OCS records activity by save and local player while telemetry is connected. The tracking date marks the start of this history.",
    "See time in the save, on foot, aboard grids by name, in planetary gravity by planet, in zero gravity, and in mapped sectors as the game reports them. The screen also shows the native save type and current mission status when available.",
    "OCS counts deaths it observes while connected. If SE2 supplies current objectives, the screen shows their IDs and states. Full mission history and Almagest progression remain under development.",
])
y=block(y,"Power Management",[
    "Take a control seat and open <b>Grid Management</b>, then <b>Power Management</b>. Whole-grid electricity shows generation, battery discharge, requested demand, power served, and available output. Spare capacity is local available output minus local requested demand, with a minimum of zero.",
    "Review battery charge, hydrogen and oxygen levels, and live storage flow. The estimated time to empty uses the recent rate of change in stored resources.",
    "Docked grids list their owners, connector pairs, and power, oxygen, and hydrogen transfer direction where available. The connected simulation must expose the data for the screen to show it.",
])
y=block(y,"Stream to Cockpit",[
    "In regular single-player SE2, take a control seat. Open Systems, Cargo, Mining, Connected Grids, Radio, GPS, or Combat on an OCS MFD. Click <b>Stream to Cockpit</b>, choose a surface on the current grid, and click <b>Start Stream</b>.",
    "The game plugin updates the assigned LCD while you occupy that seat. Changing desktop pages leaves the feed running. Return to the same seat after reopening the save to resume. To restore the previous LCD text and content mode, select its assignment and click <b>Stop Stream</b>.",
    "Use <b>Previous Page</b> or <b>Next Page</b> in the picker or bind them per MFD slot. Each LCD remembers its page and scrolls long text readouts independently.",
])
finish(y)
y=header(20,"Review bindings and find files","Inspect the active profile and locate files from OCS.","binding-review")
y=block(y,"Review Bindings",[
    "In <b>Keybindings</b>, choose <b>Review Bindings</b> to list actions assigned more than once and the inputs that trigger them. Review works on the profile you are editing, including pending edits.",
])
y=block(y,"Open your profile folders",[
    "In <b>Profile Manager</b>, choose <b>Open Profile Folder</b> for saved profiles or <b>Open Backup Profile Folder</b> for the configured backup location.",
])
y=block(y,"Find logs after a stutter",[
    "In <b>App Settings</b>, choose <b>Open Log Folder</b> for the most recent game log or <b>Open Log Folders</b> to choose among game and desktop crash log folders. Include the approximate time and game edition when sharing a stutter report.",
])
finish(y)
y=header(21,"Roadmap","Control Panel parity continues while later features are planned.","roadmap")
roadmap = (root.parent / "ROADMAP.md").read_text(encoding="utf-8")
sections = roadmap.split("\n## ")[1:]
def roadmap_height(section):
    title, _, body = section.partition("\n")
    return sum(Paragraph(escape(text.strip()), styles[style]).wrap(246, 720)[1]
               for text, style in [(title, "roadmap-title"), (body, "roadmap-body")]) + 13

heights = [roadmap_height(section) for section in sections]
split = min(range(1, len(sections)), key=lambda i: abs(sum(heights[:i]) - sum(heights[i:])))
bottoms = []
for left, column in [(48, sections[:split]), (318, sections[split:])]:
    y = 630
    for section in column:
        title, _, body = section.partition("\n")
        y = draw(escape(title), y, "roadmap-title", left=left, width=246) - 3
        y = draw(escape(body.strip()), y, "roadmap-body", left=left, width=246) - 10
    bottoms.append(y)
finish(min(bottoms))
page.save()
(output / "Operator's Manual.version").write_text(version + "\n", encoding="utf-8")






