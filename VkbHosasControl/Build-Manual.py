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
    "small": ParagraphStyle("small", fontName="Helvetica", fontSize=10, leading=13, textColor=muted),
    "roadmap-title": ParagraphStyle("roadmap-title", fontName="Helvetica-Bold", fontSize=13, leading=17, textColor=ink),
    "roadmap-body": ParagraphStyle("roadmap-body", fontName="Helvetica", fontSize=10.5, leading=13.5, textColor=muted),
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

def header(number, title, subtitle, anchor, standalone=False):
    page.bookmarkPage(anchor)
    page.addOutlineEntry(title, anchor, level=0)
    page.setFillColor(ink)
    page.rect(0, 664, 612, 128, fill=1, stroke=0)
    page.setFillColor(colors.HexColor("#8DE8FB"))
    page.setFont("Helvetica-Bold", 10)
    page.drawString(48, 757, edition_name.upper())
    publication = "ROADMAP" if standalone else "OPERATOR'S MANUAL"
    page.drawRightString(564, 757, f"{publication}  /  v{version}")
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
    if standalone:
        page.drawString(48, 31, "SE2OCS    /    Planned features")
        page.drawRightString(564, 31, "1 / 1")
        return 630
    if number == 1:
        page.drawString(48, 31, "Space Engineers 2 Operator Control Station")
    else:
        page.setFillColor(accent)
        page.drawString(48, 31, "Back to contents")
        page.linkRect("", "contents", (45, 27, 128, 41), relative=0, thickness=0)
    page.setFillColor(muted)
    page.drawRightString(551,31,f"{page.getPageNumber():02d} / ")
    page.doForm("ManualPageCount")
    return 630

def finish(y):
    if y < 62:
        raise ValueError(f"Manual page {page.getPageNumber()} overflow ({y:.1f} pt remaining)")
    page.showPage()

def contents_group(left, top, title, entries):
    page.setFillColor(colors.HexColor("#1B4769" if left==48 else "#075B63"))
    page.roundRect(left, top-29, 250, 29, 5, fill=1, stroke=0)
    page.setFillColor(colors.white)
    page.setFont("Helvetica-Bold", 12)
    page.drawString(left+10,top-19,title)
    y=top-32
    for i,(number,label,anchor) in enumerate(entries):
        if page.stringWidth(label,"Helvetica",11)>204:
            raise ValueError("Contents label too wide: "+label)
        page.setFillColor(paper if i%2==0 else colors.HexColor("#F6F9FB"))
        page.rect(left,y-24,250,24,stroke=0,fill=1)
        page.setFillColor(ink)
        page.setFont("Helvetica",11)
        page.drawString(left+10,y-16,label)
        page.setFillColor(accent)
        page.setFont("Helvetica-Bold",11)
        page.drawRightString(left+240,y-16,f"{number:02d}")
        page.linkRect("",anchor,(left,y-24,left+250,y),relative=0,thickness=0)
        y-=25
    return y-13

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
    control("Launch SE2 Directly", x+12, y+height-64, width-24, 48, True)
    labels = ["Home", "Profiles", "App Settings"]
    for index, label in enumerate(labels):
        w = (width-40)/3
        control(label, x+12+index*(w+8), y+height-99, w, 25)
    half = (width-32)/2
    control("MFD Setup and Options", x+12, y+65, half, 24, True)
    control("Grid Management", x+20+half, y+65, half, 24)
    control("Input Test", x+12, y+36, width-24, 23)
    control("SE2 Keybinds", x+12, y+7, width-24, 23)


def main_toolbar(x, y, width, height):
    labels = ["Hardware setup", "Add Custom Hardware", "Eye Tracker Setup", "Cockpit mode"]
    for index, label in enumerate(labels):
        w = (width-25)/4
        control(label, x+5+index*(w+5), y+3, w, height-6)


def bindings_lookup(x, y, width, height):
    control("Control section", x+15, y+height-42, 110, 20)
    control("Search", x+155, y+height-42, 100, 20)
    control("Check for Duplicate Keybinds", x+285, y+height-42, 200, 20, True)
    control("In-game action", x+15, y+height-74, 150, 20)
    control("Keyboard", x+177, y+height-74, 95, 20)
    control("Stick assignment name", x+285, y+height-74, 200, 20)
    page.setFillColor(colors.white)
    page.setFont("Helvetica", 9)
    for index, (action, key, assignment) in enumerate([
        ("Move Forward", "W", "SE2 / MoveForward"),
        ("Move Left", "A", "SE2 / MoveLeft"),
    ]):
        row = y+height-91-index*14
        for px, text in [(x+20,action),(x+185,key),(x+291,assignment)]:
            page.drawString(px, row, text)


def tracking_setup(x, y, width, height):
    labels = ["Tracking hardware", "Start feed test", "Tracking source",
              "Enable head-tracking freelook", "Ship  /  In Vehicle  /  On Foot  /  All"]
    for index, label in enumerate(labels):
        control(label, x+32, y+height-32-index*27, width-44, 22, index == 1)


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
    page.drawString(x+16,bottom+34,"X 125.0    Y 340.0    Z -60.0")
    page.drawString(x+16,bottom+21,"Above Ground Level  95 m")
    page.drawString(x+16,bottom+8,"Ship speed  49.8 m/s")
    page.drawRightString(x+width-14,bottom+13,"St Static   Sh Ship")
    for number, px, py in [(1,x+width-21,y-22),(2,x+252,y-55),(3,cx+45,cy+41),(4,x+174,bottom+17)]:
        pin(number,px,py)
    return draw("Illustrative radar with sample readings",bottom-5)-11


y=header(1,"Operator's Manual","Select a topic to jump to its page. Use Back to contents to return.", "contents")
y=draw("Table of contents",y,"section")-14
left=contents_group(48,y,"Getting started",[
    (2,"Install, update and launch","install"),(10,"Home dashboard and streams","visuals"),
    (3,"Profiles, hardware and binding imports","hardware"),(20,"App Settings, bindings and logs","binding-review"),
    (22,"Plugin Manager","plugin-manager")])
left=contents_group(48,left,"Controls and tracking",[
    (4,"OCS Keybindings","bindings"),(11,"SE2 Keybinds and tracking tests","visual-input"),
    (13,"Add custom hardware","visual-custom"),(5,"Tobii and tracking shortcuts","tobii"),
    (6,"OpenTrack and troubleshooting","opentrack")])
left=contents_group(48,left,"Player Management",[
    (19,"Player history and FPS Radar","management"),(24,"FPS MFD visual guide","visual-fps"),
    (25,"Personal Notes","notes"),(26,"Faction Manager","faction")])
right=contents_group(314,y,"Flight displays and navigation",[
    (7,"MFD setup and shortcuts","mfd"),(12,"MFD visual guide","visual-mfd"),
    (8,"Cargo, Systems and Damage","mfd-systems"),(9,"Combat, Mining and Radar","mfd-contacts"),
    (14,"Boost, Radio and GPS","mfd-navigation"),(18,"Topo Radar and Docking View","topo"),
    (16,"Landing Assist","landing-assist"),(21,"GPS Autopilot","autopilot")])
right=contents_group(314,right,"Grid Management and LCDs",[
    (15,"Control Panel and Power Management","grid-control"),(17,"Grid Cargo Manager and stocking","cargo-manager"),
    (23,"Cockpit LCD streams","cockpit-streams"),(27,"LCD Images","lcd-images"),
    (28,"OCS-LCDs","lcd-logic"),(29,"LCD Videos","lcd-videos")])
right=contents_group(314,right,"Looking ahead",[(30,"Roadmap","roadmap")])
finish(min(left,right))

y=header(2,"Install or update","Set up the app, keep your profiles, and choose how to launch SE2.","install")
y=block(y,"Install from Setup",[
    "Install Space Engineers 2 through Steam. Run <b>SE2OCS Setup</b> once. Both launch buttons on Home use the same app and profile. Setup includes the direct-launch plugins.",
])
y=block(y,"Update and back up profiles",[
    "Close OCS and SE2 before running the newer Setup. Keep profile backup checked. To reopen a dated backup, use <b>Profiles &gt; Load Profile File</b>.",

])
y=block(y,"Clean Install",[
    "Close OCS and SE2, then select <b>Clean Install</b> in Setup. Setup replaces the registered installation and sets aside old telemetry. OCS archives workspace settings on first launch.",
    "OCS keeps saved profiles, active bindings and your SE2 audio choice. If bindings are missing, OCS restores the last-used profile or the newest saved profile.",
])
y=block(y,"Uninstall the app",[
    "In Start, search for <b>Uninstall SE2OCS Multiplayer Playtest</b>, or use <b>Settings &gt; Apps &gt; Installed apps</b>. This removes the Playtest edition and its shortcuts. Your shared profiles and backups stay in place."
    if playtest else
    "In Start, search for <b>Uninstall KrazyIvan's SE2 Controls</b>, or use <b>Settings &gt; Apps &gt; Installed apps</b>. Uninstall removes the installed program and its shortcuts. Your profiles and backups stay in place.",
])
y=block(y,"Choose how to launch from Home",[
    "Choose <b>Launch SE2 Directly</b> and select your edition. Use <b>Manage direct-launch plugins</b> in the chooser to review plugin selections. Remove any SE2PL wrapper from that edition's Steam Launch Options.",

    "To use the optional <a href='https://se2pl.dev/download' color='#00667D'><u>SE2 Plugin Loader</u></a>, install it separately. Choose <b>Launch through SE2PL</b>, select your game edition, enable <b>SE2 Operator Control Station</b> in the loader and launch. SE2PL manages its own plugins.",
    "For direct launch, use <a href='#plugin-manager' color='#00667D'><u>Plugin Manager</u></a> on page 22 to select plugins for each edition. This installer targets Play Test build <b>4.2.0.1565</b>.",
])
finish(y)

y=header(3,"Profiles and hardware","Identify your controls or bring bindings over from another game.","hardware")
y=block(y,"1. Choose a profile",[
    "Open <b>Profiles</b> and choose <b>Create New Profile</b> for a blank setup, or select a saved profile and click <b>Load Selected</b>. Use <b>Profile Manager</b> to rename, back up or delete profiles.",
    "To start from Star Citizen or Elite Dangerous, choose <b>Profiles &gt; Import Bindings</b>. Select the game and file, match devices to slots and create a profile. Use <b>Imported inputs</b> to detect each physical control. Set keyboard, mouse and modifiers separately.",
])
y=block(y,"2. Connect your controls",[
    "Let Windows detect the devices. In <b>Hardware Setup</b>, choose the type, brand and model for each slot. Select <b>None</b> for unused slots. For unlisted devices, see <a href='#visual-custom' color='#00667D'><u>Add custom hardware</u></a>.",
    "Click <b>Identify</b>, move one device and repeat for each slot. Click <b>Save hardware setup</b> to apply the Windows IDs. A SEM connected through a VKB base can share its device.",
    "The X52 and X52 Pro use a combined HOTAS entry. Identify the X55 and X56 stick and throttle separately.",
])
y=block(y,"3. Confirm the inputs",[
    "In <b>OCS Keybindings</b>, select a device and photo angle. Click <b>Detect input</b>, then operate just that control. Use <b>Forget detected input</b> to clear an incorrect mapping. Turn on <b>Input Test</b> to see detected controls in red.",
    "In <b>Windows inputs</b>, use <b>Detect new input</b> for an axis, button or hat direction. <b>Detect axis direction</b> maps motion to a press. Xbox-mode triggers can share an axis.",
])
y=block(y,"4. Save or move your profile",[
    "Click <b>Save changes to profile</b>. Use <b>Profiles &gt; Export Profile</b> for a portable <b>.se2controls</b> copy. On another PC, use <b>Load Profile File</b>, then <b>Match controllers</b> to identify each device in its saved slot.",
])
finish(y)

y=header(4,"OCS Keybindings","Search, clear, and tune buttons, axes, and hats.","bindings")
y=block(y,"Buttons and keyboard",[
    "Select a button or key and search the dropdown for an action such as <b>Parking Brake</b>.",
    "Use <a href='#mfd-navigation' color='#00667D'><u>Hold for ship Boost</u></a> to reuse the button on foot (page 14). For a seated conflict, <b>Try Again</b> picks a new control. <b>Cancel</b> keeps the original.",
    "Assign <b>Single press</b>, <b>Double press</b> (within 350 ms) or <b>Long press</b> (hold 0.6 seconds). Single fires immediately unless shared. Axes, sliders and scroll controls are unchanged.",
    "<b>Clear</b> removes a press assignment. <b>Forget detected input</b> clears the callout's learned input.",
    "For a button or POV direction, <b>Send keyboard shortcut</b> records a key with optional Ctrl, Shift or Alt for each press type. Review overlaps, click <b>Save changes to profile</b> and keep OCS open.",
])
y=block(y,"Analog axes",[
    "Select a stick axis and choose its function. Use <b>Reverse axis</b> for the appropriate function. A shared axis can have different reversal settings for ship yaw and rover steering.",
    "Set the deadzone and response curve, then center both sticks.",
])
y=block(y,"Hats",[
    "Find native names in <b>SE2 Keybinds</b>. For third-person zoom, bind <b>Camera Distance: Zoom in</b> and <b>Zoom out</b>.",
    "Under <b>Individual direction bindings</b>, detect a direction and choose its function. Detect the center click separately for single, double or long presses.",
    "Choose <b>Whole hat / third-person orbit</b>. In <b>Orbit Settings</b>, select automatic POV diagonals, learned directions, or two analog axes. Detect both axes separately for analog orbit. You can reverse either direction, adjust speed and dead zone, and bind the center click separately.",
])
y=block(y,"Apply changes",[
    "Click <b>Save changes to profile</b>. Assignments reload while the updated plugin runs. Restart SE2 after replacing the game plugin.",
])

finish(y)

y=header(5,"Tobii and launch","Verify the tracking source before testing camera movement.","tobii")
y=block(y,"Direct Tobii",[
    "Calibrate Eye Tracker 5 with Tobii Experience, or Tracker 6 with Game Hub 5.0 or later. Keep Tobii Game Hub installed for its runtime. Open <b>Head Tracking</b>. In <b>Eye Tracker Setup</b>, select <b>Direct Tobii</b> and click <b>Start feed test</b>. Turn your head and look for changing yaw and pitch.",
    "Stop the feed test before launching SE2. Direct mode uses the installed Tobii runtime. If it attaches but no pose values appear, see <a href='#opentrack' color='#00667D'><u>OpenTrack on page 6</u></a>.",
    "For TrackIR, use the <a href='https://www.trackir.com/downloads/' color='#00667D'><u>official software download</u></a>. NaturalPoint requires the TrackIR app to be running before starting the game. SE2OCS does not yet receive TrackIR data.",
])
y=block(y,"Camera settings and shortcuts",[
    "Choose Ship, In Vehicle, On Foot, or All. <b>Apply tracking now</b> updates the active settings. Choose <b>Save changes to profile</b> to keep them across restarts.",
    "Under <b>Centered dead zone</b>, set left, right, up, and down in degrees. The shaded area in the crosshair holds the view at center. A feed test shows the live head position as a dot.",
    "Use the sliders or type an angle and press <b>Enter</b>. <b>Lock left / right</b> and <b>Lock up / down</b> mirror edits within the selected pair.",
    "Bind <b>Head tracking Recenter</b> and <b>Toggle on/off</b>. Tracking continues when you switch to OCS or another app. The toggle remembers On or Off in this profile across restarts. Press it again to resume.",
])
y=block(y,"Launch and verify",[
    "Close any old SE2 session, then click <b>Launch SE2 Directly</b>. Use a test world for the first flight.",
    "With sticks centered, turn your head. If the view stays still, check whether you left tracking off with the shortcut. In third person, hold a whole-hat orbit direction to turn without changing zoom.",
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
    "Each seat remembers its displays and placement. <b>Lock Saved Layout for This Seat</b> protects that setup from temporary changes. Use the square in an MFD header to maximize it on its monitor.",
])
y=block(y,"Read the cockpit feed",[
    "Launch directly from OCS or enable OCS in SE2 Plugin Loader. Interrupted feeds retry automatically. If readings stop, use the in-game controls. Check the game and plugin if the warning persists.",
    "<b>Disable MFDs when not in a seat</b> hides displays until you sit. <b>Save Current Layout as New Seat Default</b> copies display placement, maximized state, and saved Docking View angles and zoom into the profile template.",
    "Cargo, Systems block lists, Damage, Combat, and Mining reflect the current cockpit's grid. Cargo has a separate <b>Connected Grids</b> section for direct, locked connectors. See <a href='#landing-assist' color='#00667D'><u>Landing Assist</u></a> for approach and alignment guidance. Unavailable readings may show <b>N/A</b>.",
])
y=block(y,"Assign MFD shortcuts",[
    "Use <b>Keybinds</b> on any setup page or open <b>MFD Bindings</b> for the full list. Assign Primary and Alternate, then click <b>Save changes to profile</b> to save the current page and profile edits.",
    "Use <b>Show / hide</b> for one MFD, <b>Toggle Flight MFDs</b> for this grid’s set or <b>Toggle FPS Radar</b> for the on-foot display. Hiding the set preserves your selection. Cockpit LCDs keep streaming.",
])
y=block(y,"Flight MFD Setup",[
    "On <b>MFD Home</b>, choose <b>Page buttons</b> to place the tabs. For vertical tabs, drag the divider beside the buttons or double-click it to fit the longest word. OCS saves the width per display, grid and profile. Both sides share one width.",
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
    "The range controls cover 100 m to 20 km, including 10 km and 20 km presets. Contacts appear as SE2 makes them available. Stems show height relative to the ship. The footer shows your ship’s speed in m/s, coordinates, altitude, planet and sector. Cockpit LCDs show speed at top right.",
])
y=block(y,"Radar Options",[
    "In <b>Radar Options</b>, choose colors, turn on <b>Ore names</b> and set rates from 5 to 60 Hz (default 20). Discovery looks for new contacts. Tracking updates detected grids, ore and GPS markers.",
])

finish(y)
y=header(10,"Home dashboard","Check your equipment, launch SE2 and follow the current session.","visuals")
capture = root / "ManualImages" / ("home-playtest.png" if playtest else "home-dashboard.png")
if capture.exists():
    screenshot = ImageReader(str(capture))
    image_width, image_height = screenshot.getSize()
    width = 516
    height = min(299, width * image_height / image_width)
    page.drawImage(screenshot, 48, y-height, width=width, height=height, preserveAspectRatio=True, anchor="c")
    y -= height + 17
y=block(y,"Before and during play",[
    "Check controllers and switch profiles. <b>Launch SE2 Directly</b> uses the plugins shown. The smaller <b>Launch through SE2PL</b> button below it uses the loader’s own plugins.",
    "<b>MFD telemetry</b> compares arrivals with targets. A dash means no recent reading. Drag <b>All streams</b> to set all five targets from 5 to 60 Hz. Release to save. <b>Mixed</b> means the rates differ. Unused feeds pause. Active cockpit LCDs keep streaming.",
])
y=block(y,"Appearance and sound",[
    "The bar above the footer saves your <b>Engineer</b>, <b>Disable Home Screen Animations</b>, <b>Mute Music</b> and volume per profile. New profiles start with Male and 75% volume. SE2 pauses music and motion. Mute stays on after SE2 closes. See <b>About</b> for credits.",
])
y=draw("A cyan outline marks a dialog that needs to be closed before you can return to its parent window.", y)
finish(y)

y=header(11,"SE2 Keybinds and tracking","Use the action list to find assignment names and verify tracking.","visual-input")
y=draw("Edit native keyboard and mouse controls",y,"section")-7
y=example("binding-lookup",y,516,116,[(1,.47,.28),(2,.91,.28)],bindings_lookup)
y=numbered(y,[
    "Search by key or name. Try <b>Run</b> for Sprint or <b>Dock</b> for Park / Connect.",
    "Use <b>Change Primary</b> or <b>Change Secondary</b>. Red rows flag conflicts in the same play mode.",
])
y=draw("<b>Save</b> writes to SE2 when closed. While playing, the plugin applies changes live or OCS queues them until exit. Green <b>Change Saved to SE2</b> confirms the file write.",y)-8
y=draw("Eye Tracker Setup",y,"section")-7
y=example("tracking-setup",y,242,153,[(1,.07,48/153),(2,.07,75/153),(3,.07,129/153)],tracking_setup)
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
    "Below the plane, read ship speed in m/s, coordinates, Above Ground Level, planet, sector and system. A dash means speed is unavailable.",
])
y=draw("Custom MFD shortcut workflow",y,"section")-7
y=wizard_flow(y)
y=draw("Open <b>MFD Bindings</b> from OCS Keybindings or MFD Setup and Options. Choose the display and action, record the input, review conflicts, then choose <b>Save changes to profile</b>.",y)
finish(y)

y=header(13,"Add custom hardware","Create a named layout for a controller that Windows can detect.","visual-custom")
y=draw("In <b>OCS Keybindings</b>, choose <b>Add Custom Hardware</b>, select a slot and controller, then <b>Set up device</b>. Use <b>Test Feedback</b> to send a pulse and record whether you felt it.",y)-10
y=example("custom-hardware",y,496,285,[(1,.91,.043),(2,.260,.28),(3,.618,.242),(4,.845,.911)],custom_hardware,schematic_pins=[(1,.86,.13),(2,.40,.38),(3,.697,.28),(4,.73,.92)])
y=numbered(y,[
    "Give the layout a <b>Model name</b> so you can identify it in your profile.",
    "Review detected buttons, axes, and POV hats. Double-click a <b>Label</b> to rename it.",
    "Optionally choose a photo. Select an input row, then click that control in the photo to place its callout.",
    "Choose <b>Save changes to profile</b> to keep the layout or <b>Create hardware</b> to edit it first.",
])
y=block(y,"Reuse the layout",[
    "Use <b>Export layout</b> and <b>Import layout</b> to share labels, photos and callouts in a <b>.se2device</b> file. Pair the controller and set its bindings on the receiving PC.",
])
finish(y)

y=header(14,"Boost, Radio, and GPS","Use reserve thrust and follow contacts and waypoints.","mfd-navigation")
y=block(y,"Boost",[
    "Group reserve thrusters as <b>Boost Thrusters</b> in SE2. On the <b>Boost</b> MFD, check <b>Enable Boost Thrusters</b>. In <b>OCS Keybindings</b>, select a key or button, check <b>Hold for ship Boost</b> and save your profile.",
    "With reserves ready, hold and command movement. Boost responds immediately and follows your throttle or stick. Release to stop. Disable Boost to restore normal thruster control.",
    "Existing <b>Boost</b> bindings retain jetpack boost. To free all three presses on foot, clear Boost and check <b>Hold for ship Boost</b>. Bind <b>Cancel Autopilot</b> separately.",
])
y=block(y,"Radio and Radar",[
    "Enable the antenna and select frequencies or <b>Select All Frequencies</b>. Blue squares show grid names and distances. <b>Add GPS Location</b> saves a broadcast’s position.",
    "Radar has independent Radio and GPS layer switches. Visible GPS waypoints use light-gray octagons. Frequency selections are saved by world in the active profile.",
])
y=block(y,"Player Management  /  GPS",[
    "Open <b>GPS</b> in <b>Player Management</b> to show, hide, rename, move, or delete personal waypoints in the loaded single-player save. Use <b>Show All in Game</b> or <b>Hide All in Game</b> for personal markers, or add a new point from your position or coordinates. Edits use the game's GPS records and appear in the native GPS list.",
    "Search by name or sector. <b>All</b> clears the filters. OCS saves filters and one Home per profile and world.",
    "On a visible point choose <b>Set as Home</b>. Pick another to replace it or use <b>Clear Home</b>. See <a href='#autopilot' color='#00667D'><u>Take Me Home</u></a> on page 21.",
    "Group related markers and use the group controls to change their visibility together where SE2 permits editing. A matching group can show markers labeled <b>(Outside of Filter)</b>. <b>Info</b> shows the recorded creation date, sector, last visit within 5 km, and share status when available.",
    "<b>Send to Players</b> uses the native faction GPS list when available in the Multiplayer Playtest. The button is disabled in single-player.",
])
finish(y)

y=header(15,"Grid Management","Manage your grid and its hinge, rotor and piston subgrids.","grid-control")
y=block(y,"Find and select equipment",[
    "In <b>Grid Management &gt; Control Panel</b>, filter equipment and Ctrl-click or Shift-click to select multiple rows. <b>Reset View to Default</b> clears saved view preferences.",
])
y=block(y,"Access Remote Grid (Coming Soon)",[
    "Remote access is disabled. Use a seat on the grid you want to manage.",
])
y=block(y,"Change equipment settings",[
    "Scroll to zoom the ship map and drag to pan. Double-click or select <b>Fit map</b> to recenter. Expand groups to see members. Use the inspector for shared settings or <b>Bulk rename</b>.",
])
y=block(y,"Power Management",[
    "Open <b>Grid Management &gt; Power Management</b> while seated. Compare generation, battery discharge, demand and available output. Spare capacity is available output minus demand, down to zero.",
    "Review battery charge, gas storage and flow for your grid and mechanical subgrids. Time to empty uses recent consumption. See the Docked MFD page for transfers.",

])
y=block(y,"LCD tools",[
    "Select a block and open <b>OCS LCD Options</b> for native settings and the image library. In Single Player, choose <b>Apply Local Image</b> to display your picture.",
    "See <a href='#cockpit-streams' color='#00667D'><u>Cockpit streams</u></a> on page 23 or the Grid Management guides for <a href='#lcd-images' color='#00667D'><u>LCD Images</u></a>, <a href='#lcd-logic' color='#00667D'><u>OCS-LCDs</u></a> and <a href='#lcd-videos' color='#00667D'><u>LCD Videos</u></a> on pages 27 to 29.",
])
y=block(y,"Programmable blocks and toolbars",[
    "Edit a programmable block script. Choose <b>Check</b> to compile, or use <b>Run</b>, <b>Debug</b> and <b>Stop</b>.",
    "Choose <b>Configure toolbar</b>, a page and slot, a component or group and an action. Click <b>Assign</b> to save or <b>Clear slot</b> to remove it.",
])

finish(y)

y=header(16,"Landing Assist","Match your ship connector to a parking connector in a local single-player save.","landing-assist")
y=block(y,"Set up the display",[
    "While seated, open <b>Landing Assist</b>. Pick a <b>Ship connector</b> or use <b>Automatic</b> with the optional <b>Parking Connector</b> name filter. OCS remembers your choice per grid, even after a rename. Set <b>Detection range</b> from 10 to 100 m (default 50 m).",
])
frame(48, y-130, 516, 123)
control("Ship connector: Rear Connector  v", 60, y-31, 220, 19, selected=True)
control("Detection range: 50 m  v", 398, y-31, 153, 19)
blue, red, gold, green = map(colors.HexColor, ("#5CC4FF", "#FF707D", "#FFE04D", "#64FF97"))
def landing_marker(x, center, shade):
    page.setStrokeColor(shade)
    page.setLineWidth(1.3)
    page.circle(x, center, 16, fill=0)
    page.line(x-19, center, x+19, center)
    page.line(x, center-19, x, center+19)
for x, title, shade in ((134, "Line up the crosshairs", colors.white), (306, "[LOCKABLE]", gold),
                         (478, "Ready to Lock", green)):
    if shade == green:
        landing_marker(x, y-69, green)
    else:
        landing_marker(x-11, y-73, blue if shade == colors.white else gold)
        landing_marker(x+12, y-65, red if shade == colors.white else gold)
    page.setFillColor(shade)
    page.setFont("Helvetica-Bold", 9)
    page.drawCentredString(x, y-112, title)
y -= 144
y=block(y,"Read the scope",[
    "Move the red <b>Grid Connector</b> crosshair onto the blue ship crosshair. The tilted red ring shows the target face. Read the distance and the pitch, yaw, and roll bubbles as you approach. Aligned faces read 0 degrees.",
    "Yellow <b>[LOCKABLE]</b> means SE2 permits locking. A merged green crosshair means connectors are perfectly aligned and are <b>Ready to Lock</b>. Use SE2's connector control. If no target is detected, check range and verify the selected connector or try <b>Automatic</b>.",
])
y=block(y,"Limit thrust on approach",[
    "Check <b>Enable Landing Thrust Limit Assist</b>. Enter a whole percentage from <b>1 to 100</b> (default <b>5%</b>). Press <b>Enter</b> or click away to save per grid and profile. <b>Esc</b> cancels. Turning assist off greys out the field and keeps your value. Only maneuvering thrust near an eligible connector is limited. Gravity support and boost continue. Assign a toggle on this page or in <b>MFD Bindings</b>.",
])
y=block(y,"Save settings",[
    "<b>Landing Assist MFD Options</b> saves colors, the yellow cue and the rate (5 to 60 Hz, default 20) per grid. Use <a href='#cockpit-streams' color='#00667D'><u>Stream to Cockpit</u></a> to show the crosshairs on an LCD.",
])
finish(y)

y=header(17,"Grid Cargo Manager","Assign cargo storage rules in a local single-player save.","cargo-manager")
y=block(y,"Select and configure a container",[
    "While seated, choose your grid or an accessible mechanical subgrid, then select a container. <b>Rename Container</b> changes its in-game name. Choose categories or items, or use <b>Player Managed</b> for manual transfers only. OCS shows <b>Changes to Container Saved</b> after SE2 confirms an edit.",
    "The profile remembers the grid, container, and expanded categories. <b>Reset View to Default</b> restores the cargo view and keeps sorting settings and the Control Panel view.",
    "Green <b>Conveyors - OK</b> means the container has a conveyor connection. Red <b>No Conveyors Connected</b> means none was found. Item filters and disconnected connectors can block individual routes.",
])
y=block(y,"Start and stop sorting",[
    "<b>Enable Cargo Sorting on Grid</b> sorts between dedicated cargo containers, even with OCS closed or the seat empty. Reactor fuel, gas tanks, and cockpit inventories are excluded. <b>Disable Cargo Sorting on Grid</b> pauses that grid's rules and keeps assignments and quotas for later. An enabled docked grid can still use eligible containers on the disabled grid.",
])
y=block(y,"Set stocking quotas",[
    "Select a container with specific assignments and click <b>Set Stocking Target</b>. Enter an inventory quantity per item or leave it blank. Sorting moves available stock up to the target and keeps existing surplus. <b>All</b>, <b>None</b>, and <b>Player Managed</b> cannot use stocking targets.",
])
y=block(y,"None · Keep this container empty",[
    "<b>None</b> clears contents into matching storage first, then reachable unfiltered storage with room. Cargo stays put if no route or space is available. Use <b>None</b> for automated offloading after docking a mining ship to a receiving grid with a locked connector.",
])
y=block(y,"All · Normal cargo storage",[
    "All works like standard storage. OCS can push overflow into it and does not pull items into it. Normal conveyor pulls still work. In-game sorter filters and direction take priority over OCS routing.",
])
finish(y)
y=header(18,"Topo Radar and Docking View","Survey the terrain and line up two connectors.","topo")
y=draw("Topo Radar",y,"section")-8
figure_top = y
page.drawImage(str(root / "ManualImages" / "topo-horizon.png"), 356, y-173, width=208, height=173,
               preserveAspectRatio=True, anchor="c")
draw("Example at 32 m above ground", y-178, "small", left=356, width=208)
for item in [
    "Your profile remembers separate ranges for gravity and space (500 m or 1–10 km, plus <b>100 m</b> in space). Drag to save the grid’s angle. <b>Set as New Grid Default</b> copies it to new grids.",
    "In gravity, the upper-right horizon shows pitch, bank, height above ground (<b>AGL</b>) and speed. Positive pitch means nose up. L and R show bank direction. A dash means no reading.",
    "The instrument hides in space and in Docking View. Double-click the map to restore your profile default. <b>Reset Topo View</b> restores the original angle."
]:
    y=draw(item,y,width=292)-8
y=min(y,figure_top-195)-6
y=draw("Planet contours are 20 m apart. Stations are blue, vehicles teal and possible caves red. <b>(SAFE ZONE)</b> covers the grid. Shading shows slopes. <b>Partial</b> scans can miss rock.",y)-5
y=draw("<b>Inspect Scan</b> remembers window size, position and style (Solid, Contour or Wireframe). Drag to orbit, scroll to zoom. After 15 s out of range, the view switches to the nearest rock or clears.",y)-5
y=draw("<b>Show Ore Hotspots</b> enables <b>Ore</b> on this MFD’s Radar page and clears the yellow notice. Green marks detector contacts. Amber marks possible ore in Single Player. Hover for details.",y)-5
y=draw("<b>Add Asteroid GPS</b> marks the nearest surface sampled at capture. Enter a name and click <b>Save GPS</b>. Find it in <b>Player Management</b> under <b>GPS</b>. Multiplayer Play Test supports copying only.",y)-9
y=block(y,"Docking View",[
    "Set <b>Docking range</b> (20–5,000 m). <b>Auto Docking View</b> looks for compatible ports near your connector. For manual control, check <b>Manual Docking View</b> and use Enter, Exit or your binding. A green diamond marks your port and a green dot marks the target.",
    "In <b>Topo Radar Options</b>, set hull transparency and rate (5–60 Hz, default 20), then click <b>Apply</b>. <b>Hull estimate</b> shows the bounds if block detail is missing.",
    "Drag or use a hat to orbit. Dragging pauses scans. Scroll to zoom. <b>Set View As Default Zoom/Angle</b> saves this seat’s view. Double-click or use <b>Reset Docking View Camera</b> to restore it.",
])

finish(y)
y=header(19,"Player Management","Review your history and use FPS Radar while on foot.","management")
y=block(y,"Player Management",[
    "Open <b>Player Management</b> on the Home sidebar. Choose <b>GPS</b> to manage waypoints and Home, even on foot (page 14). History follows your save and player.",
    "See time in the save, on foot, aboard grids by name, in planetary gravity by planet, in zero gravity, and in mapped sectors as the game reports them. The screen also shows the native save type and current mission status when available.",
    "Choose <b>Session History</b>, <b>Exploration Journal</b> or <b>Death Log</b> on the left. Find or create a Visit GPS or Recovery GPS from recorded positions. See <a href='#notes' color='#00667D'><u>Personal Notes</u></a> and <a href='#faction' color='#00667D'><u>Faction Manager</u></a> for notebooks.",
])
y=block(y,"FPS MFD",[
    "Choose <b>Show FPS MFD</b> in Player Management or <b>Open FPS MFD</b> under <b>On-Foot Display</b> in MFD Setup. Player Management shows when it is off, waiting for a save, or hidden while seated. See the <a href='#visual-fps' color='#00667D'><u>FPS MFD visual guide</u></a>.",
    "Set 10–100 m in 10 m steps. New profiles start at 20 m. Drag to orbit, select <b>Save View</b> to keep the angle, or <b>Reset View</b> to restore it. Scanning pauses during dragging and when the MFD is hidden.",
    "In <b>FPS Radar Options</b>, pick separate colors for <b>Static grids</b> and <b>Mobile grids</b>. Set the update rate from 5 to 60 Hz (default 20 Hz). Tubes show conveyors. Pulsing diamonds mark cargo containers and connectors.",
])
y=block(y,"Change displays without losing your view",[
    "In <b>MFD Setup and Options &gt; MFD Bindings</b>, assign <b>Toggle FPS Radar</b> to a key or controller button. Use it to hide and restore the on-foot display. Use <b>Toggle Flight MFDs</b> for the seated set on your current grid.",
    "For a ship’s power readings, open <a href='#grid-control' color='#00667D'><u>Grid Management &gt; Power Management</u></a> on page 15.",
])
finish(y)
y=header(20,"Bindings, settings, and logs","Review the active profile and find diagnostic files.","binding-review")
y=block(y,"Grid power bindings",[
    "Use <b>Toggle Grid Power On/Off</b> for one button, or assign <b>Toggle Grid Power On</b> and <b>Toggle Grid Power Off</b> separately. Existing Power bindings use the toggle.",
])
y=block(y,"Review Bindings",[
    "<b>Review Bindings</b> lists duplicate assignments for the profile you are editing, including pending changes.",
    "To detect a toggle position, move into it from a different position. A VIRPIL OFF center requires a configured virtual button.",
])
y=block(y,"Open your profile folders",[
    "Open <b>Profiles</b> for saved files, backups and <b>About Profiles</b>. On a new PC, match controllers to their original slots to keep bindings. If a profile fails to load, open <b>Show compatibility details</b>.",
])
y=block(y,"App settings and updates",[
    "<b>App Settings</b> manages shortcuts and game audio. Enable <b>Keep SE2 audio playing while an OCS window has focus</b> and select <b>Save</b>. Other apps keep SE2’s normal behavior.",
    "On Home, <b>All streams</b> sets discovery, tracking, Topo Radar and every grid’s Landing Assist rate in this profile. It also sets FPS Radar across profiles. For a suggested rate, choose <b>Optimize Stream Rates for my Hardware</b> on Home or in App Settings, then <b>Save</b>.",
    "OCS suggests 5 Hz for unknown or below-minimum hardware, 23 Hz at minimum, 42 Hz at recommended and 60 Hz at the high end. Compare <b>Received / Target</b> on Home. Motion can update faster than terrain. Lower rates if SE2 stutters.",
    "The release status button opens GitHub releases after the startup check.",
])
y=block(y,"Find logs after a stutter",[
    "In <b>App Settings &gt; Diagnostics</b>, use <b>Open Latest Log Folder</b> or <b>Browse Log Folders</b> for game and desktop logs. Include the incident time and game edition in your report.",
    "Use <b>Submit Feedback or Bug Report</b> in the sidebar to open the SE2OCS feedback form.",
])
finish(y)
y=header(21,"GPS Autopilot","Experimental flight assistance for local and hosted games.","autopilot")
y=block(y,"Check a route before departure",[
    "In <b>MFD Setup and Options</b>, set speed, clearance and heading in <b>Autopilot Settings</b>. Bind <b>Cancel Autopilot</b> to a single press in <b>MFD Bindings</b>.",
    "Pick a visible GPS. <b>Check route</b> estimates time, gravity, fuel, power and lift.",
    "<b>Start GPS Flight</b> slows from steady cruise for arrival. The default limit is 100 m/s.",
    "OCS aims for 250 m above terrain or 250 m from the hull at a confirmed asteroid GPS. Defaults are 75 m of terrain clearance and 500 m at stations. Land or dock manually.",
    "<b>Set as Home</b> replaces Home. <b>Take Me Home</b> (experimental) shows and selects Home, checks the route and starts flight. A red <b>FLIGHT NOT POSSIBLE</b> explains a refusal.",
    "<b>Face direction of travel</b> aims along the route. With enough lift, OCS rights the ship within 45° of horizontal and stops roll correction past 55°. Steering pauses automatic turns.",
])
y=block(y,"Stopping in atmosphere",[
    "On arrival, a protective stop or <b>STOP FLIGHT</b>, OCS levels or turns for lift. Allow room for rotation and altitude loss. Recovery needs gyros and thrust.",
    "Steer to take over rotation. <b>Cancel Autopilot</b> returns control while seated or brakes on foot.",
])
y=block(y,"Keep control",[
    "Allow 2 km for passing rocks and 10 km for hostiles. Late detection can reduce clearance.",
    "Single Player · Use dampeners with <b>Continue while I walk aboard</b>. Stray over 2.5 m from ship blocks and OCS brakes. Home also offers <b>STOP FLIGHT</b>.",
    "<b>Escape Gravity</b> needs no GPS. It climbs and flies 5–180 seconds beyond gravity (default 30).",
])
y=block(y,"Optional crew alerts",[
    "<b>Crew alerts &gt; Find sound blocks</b> assigns arrival, interruption, attack and enemy cues per grid and profile. Use powered, idle blocks with looping off. Manual stops stay quiet.",
])
finish(y)
y=header(22,"Plugin Manager","Choose local plugins for direct launches from OCS.","plugin-manager")
y=block(y,"Add and enable a plugin",[
    "On the Home sidebar, open <b>Plugin Manager</b> below <b>Head Tracking</b>. Select <b>Browse for Plugins</b> and choose one or more local SE2 plugin DLLs.",
    "Each DLL appears unchecked under <b>Single Player</b> and <b>Multiplayer Play Test</b>. Switch between the edition buttons and check the plugin in each edition where you want it to load. OCS remembers the two selections independently.",
    "<b>SE2OCS</b> is the first entry and is always enabled for direct launches.",
])
y=block(y,"Apply or change your selection",[
    "Close Space Engineers 2 and launch the chosen edition directly from OCS. Restart the game through OCS whenever you change which plugins are enabled.",
    "Check compatibility with the installed game build before enabling a plugin, especially for Multiplayer Play Test. If OCS reports a missing DLL, uncheck it or remove the old entry and browse for its new location.",
    "<b>Remove</b> deletes the entry from both edition lists and leaves the DLL on disk.",
])
y=block(y,"Launch through SE2PL",[
    "SE2PL uses its own plugin selections. To manage plugins for a launch through SE2PL, use the loader's plugin list.",
])
finish(y)

y=header(23,"Cockpit LCD streams","Match a desktop MFD to a physical screen on your grid.","cockpit-streams")
y=block(y,"Find the right screen",[
    "In a powered cockpit, open the MFD page and select <b>Stream to Cockpit</b>. Use <b>Identify Screens</b> to match SE2 names and numbers to the picker, then <b>Stop Identifying</b>.",
    "Check the destination before clicking <b>Start Stream</b>. Changes take effect immediately.",
])
y=draw("Example cockpit layout",y,"section")-8
for index,(source,target,reading) in enumerate([
    ("SOURCE PAGE","SE2 SCREEN","WHAT YOU SEE"),
    ("MFD 2  /  Topo Radar","Main Big (5)","Terrain or Docking View"),
    ("MFD 4  /  Landing Assist","CustomDisplay08 (8)","Crosshairs and distance"),
    ("MFD 3  /  Systems","Left big (1)","Scrolling system readings"),
]):
    page.setFillColor(ink if index==0 else (paper if index%2 else colors.HexColor("#F6F9FB")))
    page.rect(48,y-24,516,24,fill=1,stroke=0)
    page.setFillColor(colors.white if index==0 else ink)
    page.setFont("Helvetica-Bold" if index==0 else "Helvetica",9 if index==0 else 10.5)
    for x,value in zip((59,237,388),(source,target,reading)):
        page.drawString(x,y-16,value)
    y-=24
y=block(y-16,"Change the view from the source MFD",[
    "<b>Radar</b>, <b>Topo Radar</b> and <b>Landing Assist</b> target up to 24 fps independently of desktop rates. Set range or <b>Auto Docking View</b> on the source MFD. Docking hides the horizon.",
    "<b>Multiplayer Play Test (experimental)</b> shows graphics only to the OCS pilot in that seat. Others see the original LCD. Reassign after reconnecting if SE2 provides no stable world ID.",
    "<b>Text pages</b> include Systems, Cargo, Mining, Connected Grids, Radio and Combat. Use <b>Previous Page</b> and <b>Next Page</b> in the picker to change the text on the LCD.",
])
y=block(y,"Move, replace or stop a feed",[
    "Changing desktop pages or hiding MFDs leaves the feed running. In <b>Manage Cockpit Stream</b>, <b>Move Stream</b> frees the old LCD. <b>Replace Stream</b> takes over the new one. <b>Move &amp; Replace</b> does both.",
    "Standing up restores the previous contents of graphical screens. In Single Player, sit on that grid with the same profile to resume. Use <b>Stop Stream</b> to remove an assignment.",
])
finish(y)

y=header(24,"FPS MFD visual guide","Recognize terrain, equipment, and cargo access points.","visual-fps")
for x, filename, caption in [(48, "fps-radar.png", "Equipment at 10 m"), (312, "fps-tunnel.png", "Tunnel cutaway at 60 m")]:
    capture = ImageReader(str(root / "ManualImages" / filename))
    frame(x, y-218, 252, 218)
    page.drawImage(capture, x, y-218, width=252, height=218, preserveAspectRatio=True, anchor="c")
    draw("<b>"+caption+"</b>", y-224, left=x, width=252)
y=draw("Both views use example telemetry. Actual coverage depends on the surfaces SE2 reports.",y-249)-12
y=numbered(y,[
    "By default, static grids are steel blue and mobile grids are teal, even when parked. Choose your own colors in <b>FPS Radar Options</b>. Flat deck sections blend together. Zooming out keeps up to 4,096 blocks per grid within 10 m and another 4,096 farther out.",
    "The wedge shows your heading. The engineer steps only as you move on foot. Drag below the horizon to look up. Near walls fade when they block the camera. Scanned decks and walls hide terrain behind them.",
    "In a tunnel, orbit to inspect the floor, sides and ceiling. Foreground rock fades most around the engineer. Gaps can mean the scan has too few samples. Move closer or reduce the range before assuming a path is clear.",
    "Green dots mark storage. Yellow diamonds mark cargo access. Conveyor tubes follow their ports. Isolated conveyors pulse red. A red edge flash points toward a hit, using the top or bottom for camera-aligned hits.",
])
finish(y)

y=header(25,"Personal Notes","Player Management  /  Personal Notes","notes")
page.drawImage(str(root / "ManualImages" / "personal-notes.png"),48,y-255,width=516,height=255,preserveAspectRatio=True,anchor="c")
y=block(y-270,"Choose a notebook",[
    "Each OCS profile has separate notes for each game save. Entering a save opens its notebook. Use <b>Game save</b> to switch even with SE2 closed. <b>Refresh Saves</b> checks for local saves. <b>Current Save</b> returns to the active game.",
    "Check the profile and save above the toolbar. Editing another notebook leaves the active save’s notes alone. OCS saves changes automatically on this PC. Press <b>Ctrl+S</b> to save immediately.",
])
y=block(y,"Format and move notes",[
    "Select text to change font, size, color or emphasis. Use <b>Strike</b> to cross off a task. Choose bullets or numbers, adjust the indent with the arrows and align paragraphs.",
    "Use <b>Export</b> to keep a WordPad-compatible Rich Text Format (.rtf) copy in a Windows folder. <b>Import</b> replaces the selected notebook after confirmation if it contains text. Check the name before confirming.",
    "The text stays under %APPDATA%\\SpaceEngineers2\\VkbHosas\\PersonalNotes. Export your notes separately when moving a profile to another PC. See <a href='#faction' color='#00667D'><u>Faction Manager</u></a> for sharing.",
])
finish(y)

y=header(26,"Faction Manager","Player Management  /  Faction Manager  /  Experimental Multiplayer Play Test","faction")
page.drawImage(str(root / "ManualImages" / "faction-notes.png"),48,y-233,width=516,height=233,preserveAspectRatio=True,anchor="c")
y=block(y-248,"Set up shared notes",[
    "Single Player shows <b>(Coming Soon)</b> and disables Faction Manager. Personal Notes remain available.",
    "In Multiplayer Play Test, use the same OCS build, save and faction. The host selects an online <b>Faction Owner</b> and clicks <b>Designate</b>. SE2 permissions stay unchanged.",
    "Everyone can edit while the owner is online. Click <b>Save Notes</b> and wait for confirmation. The owner’s PC holds the master copy. Others can read their copies offline. Use <b>Transfer</b> to nominate a successor. A new owner must accept.",
    "If another player saves first, <b>Export</b> your draft, then <b>Reload</b> and merge your edits. Importing a file prepares a draft. Click <b>Save Notes</b> to share it.",
])
y=block(y,"Send a separate copy",[
    "In <b>Personal Notes</b>, choose <b>Share Note</b> and an online faction member. The host relays the copy. In <b>Inbox</b>, use <b>Copy Selection</b> or <b>Copy All</b>, then paste into your notebook.",
    "Keep formatted messages under 32 KB. This build still needs a live multiplayer test. Export important work before testing.",
])
finish(y)

def lcd_example(name):
    page.drawImage(str(root / "ManualImages" / (name + ".png")),48,336,width=516,height=306,
                   preserveAspectRatio=True,anchor="c")
    return 318

header(27,"LCD Images","Grid Management  /  Place a full-color picture on a powered LCD in Single Player.","lcd-images")
y=lcd_example("lcd-images")
y=block(y,"Fit a wide image to a smaller screen",[
    "Open <b>LCD Images</b> even with SE2 closed. Use <b>Add Folder</b>, <b>Import Images</b> or drop a PNG or JPEG into the library. Decline copying to keep an external file in <b>Load History</b>. Select the picture, choose <b>Grid LCD</b> and click <b>Prepare for LCD</b>. Check the name and resolution before editing.",
    "Here a 2172 × 724 image goes onto a 1024 × 512 LCD. <b>Fit</b> keeps the full picture. <b>Fill</b> crops the sides. Zoom and reposition the preview to keep important details visible.",
])
y=block(y,"Apply and save",[
    "Select <b>Apply Local Image</b> to replace the rotation. Check the front of the LCD and save the world. <b>Export LCD PNG</b> is optional. No Mod SDK is required for local display.",
    "Keep the generated image files on this PC. SE2 saves the reference. Other players do not receive the picture automatically.",
])
finish(y)

header(28,"OCS-LCDs","Grid Management  /  Build a status board once and reuse it across your fleet.","lcd-logic")
y=lcd_example("lcd-logic")
y=block(y,"Build and save a Logic Setup",[
    "Drag a reading from <b>Functions</b> into <b>Display order</b>. Move rows to change the order on the panel. Select <b>Battery</b>, enable <b>Bar</b> and set <b>Alert below</b> to 20% for a low-charge warning.",
    "Name the layout and choose <b>Save Setup</b>. To reuse it, select the saved setup, click <b>Load</b>, choose another <b>Target LCD</b> and select <b>Apply to LCD</b>. Each copy is independent. Use <b>Load from LCD</b> to edit an assigned layout.",
])
y=block(y,"Choose how the panel updates",[
    "<b>Live · Native SE2 text</b> updates while seated. Rows share a font and color. Alerts turn text amber. Use <b>Stop &amp; restore</b> to return to the previous settings.",
    "<b>Styled image · Local snapshot</b> uses per-row fonts, sizes and colors. It replaces the image rotation and clears text. Apply again to refresh the values.",
])
finish(y)

header(29,"LCD Videos","Grid Management  /  Play a short loop on a Single Player LCD.","lcd-videos")
y=lcd_example("lcd-video")
y=block(y,"Prepare a four-second loop",[
    "Choose <b>Add Folder</b> or <b>Import Videos</b>. Select a video and a powered <b>Target LCD</b>. Drag the playhead to the desired start or use <b>Restart</b> for the first frame.",
    "Select <b>Fit</b> or <b>Fill &amp; crop</b>. Four seconds at 24 fps uses 96 frames. Choose 12 fps to halve the frame count. <b>Loop preview</b> controls desktop playback.",
])
y=block(y,"Set the sound and apply",[
    "Use <b>None · Silent</b> or select an idle sound block for a one-time <b>Start cue</b>. The block plays its own configured sound. The movie soundtrack plays only in the desktop preview.",
    "Click <b>Apply loop to LCD</b> to replace the panel’s text and image rotation. Save the world and keep the local files so the loop can resume after a restart. Video stays on this PC.",
])
finish(y)

def roadmap_groups():
    roadmap = (root.parent / "ROADMAP.md").read_text(encoding="utf-8")
    groups = {}
    for section in roadmap.split("\n## ")[1:]:
        intro, *entries = section.strip().split("\n### ")
        label, _, description = intro.partition("\n")
        if label in groups or not entries:
            raise ValueError(f"Check roadmap group {label}")
        topics = []
        for entry in entries:
            title, _, body = entry.partition("\n")
            if not title.strip() or not body.strip():
                raise ValueError(f"Incomplete roadmap entry {title}")
            topics.append((escape(title.strip()), escape(body.strip())))
        groups[label] = (escape(description.strip()), topics)
    if set(groups) != {"New features", "Planned enhancements", "Disabled preview"}:
        raise ValueError("Update roadmap layout for changed groups")
    return groups

def draw_roadmap(standalone=False):
    header(30, "Roadmap", "Plans for OCS. Some depend on future SE2 capabilities.", "roadmap", standalone=standalone)
    groups = roadmap_groups()
    # Leave room for the disabled preview so it cannot be mistaken for an active tool.
    preview, items = groups["Disabled preview"]
    if len(items) != 1 or preview:
        raise ValueError("Check the disabled preview panel")
    title, details = items[0]
    h = Paragraph(details, styles["roadmap-body"]).wrap(492, 720)[1]
    panel_top = 64 + 44 + h
    page.setFillColor(colors.HexColor("#FFF3D8"))
    page.roundRect(48, 64, 516, panel_top-64, 6, fill=1, stroke=0)
    page.setFillColor(colors.HexColor("#734907"))
    page.setFont("Helvetica-Bold", 12)
    page.drawString(60, panel_top-20, f"Disabled preview   /   {title}")
    draw(details, panel_top-28, "roadmap-body", left=60, width=492)
    for left, label, tint in [(48, "New features", "#1B4769"), (318, "Planned enhancements", "#075B63")]:
        description, entries = groups[label]
        page.setFillColor(colors.HexColor(tint))
        page.roundRect(left, 593, 246, 49, 6, fill=1, stroke=0)
        page.setFillColor(colors.white)
        page.setFont("Helvetica-Bold", 14)
        page.drawString(left+11, 622, label)
        page.setFont("Helvetica", 10.5)
        if page.stringWidth(description, "Helvetica", 10.5) > 224:
            raise ValueError(f"Roadmap description too wide for {label}")
        page.drawString(left+11, 605, description)
        y = 581
        used = sum(Paragraph(text, styles[style]).wrap(246, 720)[1]
                   for title, body in entries
                   for text, style in [(title, "roadmap-title"), (body, "roadmap-body")]) + 2*len(entries)
        gap = (y - used - panel_top - 12) / max(len(entries)-1, 1)
        if gap < 5:
            raise ValueError(f"Roadmap column overflow for {label} ({gap:.1f} pt gap)")
        for title, body in entries:
            y = draw(title, y, "roadmap-title", left=left, width=246) - 2
            y = draw(body, y, "roadmap-body", left=left, width=246) - gap
    finish(64)

draw_roadmap()
page.beginForm("ManualPageCount", 0, 0, 612, 792)
page.setFillColor(muted)
page.setFont("Helvetica", 9)
page.drawRightString(564, 31, f"{page.getPageNumber() - 1:02d}")
page.endForm()
page.save()
(output / "Operator's Manual.version").write_text(version + "\n", encoding="utf-8")

if os.environ.get("SE2OCS_STANDALONE_ROADMAP") == "1":
    page = canvas.Canvas(str(output / "SE2OCS Roadmap.pdf"), pagesize=(612, 792))
    page.setTitle(f"SE2OCS Roadmap v{version}")
    page.setAuthor("KrazyIvan's SE2 Operator Control Station")
    draw_roadmap(standalone=True)
    page.save()






