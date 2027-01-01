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
    "intro": ParagraphStyle("intro", fontName="Helvetica", fontSize=11, leading=14, textColor=muted),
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
    title_lines = ["Current Features waiting for", "Support and Function through SE2"] if anchor=="support" else [title]
    for i,line in enumerate(title_lines):
        title_size = min(21 if len(title_lines)>1 else 30, 365 * 30 / page.stringWidth(line, title_font, 30))
        page.setFont(title_font, title_size)
        page.drawString(48, 704 + (1-i)*23 if len(title_lines)>1 else 711, line)
    page.setFillColor(colors.HexColor("#C6D8E8"))
    subtitle_size = min(10.5, 370 * 10.5 / max(1, page.stringWidth(subtitle, "Helvetica", 10.5)))
    if subtitle_size < 9.5:
        raise ValueError(f"Shorten subtitle on page {number} to keep clear of the logo")
    page.setFont("Helvetica", subtitle_size)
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
    page.roundRect(left, top-25, 250, 25, 5, fill=1, stroke=0)
    page.setFillColor(colors.white)
    page.setFont("Helvetica-Bold", 12)
    page.drawString(left+10,top-17,title)
    y=top-27
    for i,(number,label,anchor) in enumerate(entries):
        if page.stringWidth(label,"Helvetica",11)>204:
            raise ValueError("Contents label too wide: "+label)
        page.setFillColor(paper if i%2==0 else colors.HexColor("#F6F9FB"))
        page.rect(left,y-17,250,17,stroke=0,fill=1)
        page.setFillColor(ink)
        page.setFont("Helvetica",11)
        page.drawString(left+10,y-13,label)
        page.setFillColor(accent)
        page.setFont("Helvetica-Bold",11)
        page.drawRightString(left+240,y-13,f"{number:02d}")
        page.linkRect("",anchor,(left,y-17,left+250,y),relative=0,thickness=0)
        y-=18
    return y-4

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
    control("MFD Setup", x+12, y+65, half, 24, True)
    control("Grid Management", x+20+half, y+65, half, 24)
    control("Input Test", x+12, y+36, width-24, 23)
    control("SE2 Keybinds", x+12, y+7, width-24, 23)


def main_toolbar(x, y, width, height):
    labels = ["Hardware Setup", "Import Bindings", "Head Tracking", "Cockpit mode"]
    for index, label in enumerate(labels):
        w = (width-25)/4
        control(label, x+5+index*(w+5), y+3, w, height-6)


def bindings_lookup(x, y, width, height):
    control("Control section", x+15, y+height-42, 110, 20)
    control("Search", x+155, y+height-42, 100, 20)
    control("Check for Duplicate Keybinds", x+285, y+height-42, 200, 20, True)
    control("In-game label", x+15, y+height-74, 112, 20)
    control("Primary", x+135, y+height-74, 63, 20)
    control("Secondary", x+205, y+height-74, 72, 20)
    control("Stick assignment name", x+285, y+height-74, 200, 20)
    page.setFillColor(colors.white)
    page.setFont("Helvetica", 9)
    for index, (action, key, assignment) in enumerate([
        ("Forward", "W", "SE2 / MoveForward · Analog"),
        ("Move Left", "A", "SE2 / MoveLeft · Analog"),
    ]):
        row = y+height-91-index*14
        for px, text in [(x+20,action),(x+142,key),(x+291,assignment)]:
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
    page.drawString(x+16,bottom+8,"Ship speed  49.8 m/s       Speed Limiter: Enabled")
    page.drawRightString(x+width-14,bottom+13,"St Static   Sh Ship")
    for number, px, py in [(1,x+width-21,y-22),(2,x+252,y-55),(3,cx+45,cy+41),(4,x+230,bottom+16)]:
        pin(number,px,py)
    return draw("Illustrative radar with sample readings",bottom-5)-11


header(1,"Introduction to SE2OCS","A free, open-source Windows app that runs alongside Space Engineers 2 (SE2).", "contents")
draw("What can I do with it?",645,"section",48,250)
draw("How does it connect?",645,"section",314,250)
tools_bottom=draw(
    "Set up a joystick, check your cargo or follow live radar and docking guidance as you fly. Keep OCS beside the game on one screen or move it to a second monitor.",
    622,"intro",48,250)
plugin_bottom=draw(
    "A plugin runs inside SE2 on your PC. It sends live data like ship speed to OCS. If you turn on your ship’s lights in OCS, the plugin passes that command back to SE2.",
    622,"intro",314,250)
y=min(tools_bottom,plugin_bottom)-9
page.setFillColor(paper)
page.roundRect(48,y-30,516,30,5,fill=1,stroke=0)
draw("Choose <a href='#install' color='#00667D'><b>Launch SE2 Directly</b></a> in OCS to load the included plugin. The SE2 Plugin Loader is optional.",y-8,"small",58,496)
y-=40
draw("Table of contents",y,"section")
page.setFillColor(muted)
page.setFont("Helvetica",10)
page.drawRightString(564,y-13,"Select a topic to jump to its page.")
y-=24
left=contents_group(48,y,"Getting started",[
    (2,"Install, update and launch","install"),(10,"Home dashboard and streams","visuals"),
    (3,"Profiles, hardware and binding imports","hardware"),(20,"App Settings, bindings and logs","binding-review"),
    (22,"Plugin Manager","plugin-manager")])
left=contents_group(48,left,"Controls and tracking",[
    (4,"OCS Keybindings","bindings"),(11,"SE2 Keybinds and tracking tests","visual-input"),
    (13,"Add custom hardware","visual-custom"),(5,"Tobii and tracking shortcuts","tobii"),
    (6,"OpenTrack and troubleshooting","opentrack")])
left=contents_group(48,left,"Player Management",[
    (19,"Live Status, GPS and Toolbar States","management"),(24,"FPS Radar and on-foot display","visual-fps"),
    (25,"Personal Notes","notes"),(26,"Faction Manager","faction")])
left=contents_group(48,left,"Grid planning",[
    (34,"Building Tools and Help","building-tools"),(30,"Grid Project Manager","grid-projects"),(31,"Blueprint/Layout Editor","grid-layout")])
right=contents_group(314,y,"Flight displays and navigation",[
    (7,"MFD setup and shortcuts","mfd"),(12,"MFD visual guide","visual-mfd"),
    (8,"Cargo, Systems and Damage","mfd-systems"),(9,"Combat, Mining and Radar","mfd-contacts"),
    (14,"Boost, Radio and Docked","mfd-navigation"),(18,"Topo Radar and Docking View","topo"),
    (16,"Landing Assist","landing-assist"),(21,"GPS Autopilot","autopilot")])
right=contents_group(314,right,"Grid Management",[
    (15,"Control Panel and Power Management","grid-control"),(17,"Cargo and production quotas","cargo-manager"),
    (32,"Docking Manager and Autopilot","auto-dock")])
right=contents_group(314,right,"LCDs and audio",[
    (23,"Cockpit LCD streams","cockpit-streams"),(27,"LCD Images","lcd-images"),
    (28,"OCS-LCDs","lcd-logic"),(29,"LCD Videos and Audio Panel","lcd-videos")])
right=contents_group(314,right,"Feature support and plans",[(33,"Current features awaiting support","support"),(35,"Roadmap","roadmap")])
finish(min(left,right))

y=header(2,"Install or update","Set up the app, keep your profiles, and choose how to launch SE2.","install")
y=block(y,"Install from Setup",[
    "Install SE2 through Steam and run <b>SE2OCS Setup</b>. Both launch options share a profile. Setup includes the direct-launch plugins. If OCS is running, switch to its window.",
])
y=block(y,"Update and back up profiles",[
    "Save and exit SE2. Click the status on Home, then <b>Update OCS</b>. OCS checks the file and closes as Setup opens. Keep backups on. Restore with <b>Profiles &gt; Load Profile File</b>.",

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
    "Choose <b>Launch SE2 Directly</b> and select your edition. Remove any SE2PL wrapper from its Steam Launch Options. Review selections in <b>Plugin Manager</b>.",

    "For <b>Launch through SE2PL</b>, install <a href='https://se2pl.dev/download' color='#00667D'><u>SE2 Plugin Loader</u></a> separately. Select an edition and enable <b>SE2 Operator Control Station</b> in the loader. It uses the open OCS window or starts the app.",
    "For direct launch, choose plugins per edition in <a href='#plugin-manager' color='#00667D'><u>Plugin Manager</u></a> (page 22). This build targets Single Player <b>4.1.1.97</b> and Multiplayer Play Test <b>4.2.0.1570</b>.",
    "The host runs the world. Guests join it. Treat experimental Play Test features as unverified.",
])
finish(y)

y=header(3,"Profiles and hardware","Identify your controls or bring bindings over from another game.","hardware")
y=block(y,"1. Choose a profile",[
    "In <b>Profiles</b>, create or load a profile. To start from a copy, use <b>Profile Manager &gt; Save Profile As</b>.",
    "Use <b>Import Bindings</b> for Star Citizen or Elite Dangerous before or after detection. Match device slots and load the profile. Under <b>Imported inputs</b>, use <b>Match detected inputs</b> for older imports. Set keys, mouse and modifiers separately.",
])
y=block(y,"2. Connect your controls",[
    "In <b>Hardware Setup</b>, choose a model or <a href='#visual-custom' color='#00667D'><u>Add Custom Hardware</u></a>. Click <b>Identify</b> and move a control. Use <b>Add Panel</b> for slots beyond the first six. <b>Remove</b> clears an extra slot and its bindings when you click <b>Save hardware setup</b>. Use <b>Undo</b> before saving to keep it.",
    "X52 and X52 Pro each use one HOTAS entry. Identify X55 and X56 parts separately. A VKB SEM can share its base.",
    "<b>WINWING / WINCTRL</b> · Choose the base, installed grip and options. Identify each Windows device separately. In <b>WINWING inputs</b>, click <b>Read inputs</b> after changing SimAppPro modes. Use Input Test and right-click to label controls. Feedback tests a supported force axis manually. SE2 does not drive effects through OCS.",
    "<b>Azeron</b> · Select <b>Keypad</b> and Cyborg I or II. Set DirectInput in Azeron software and detect each axis. In keyboard mode bind the keys the keypad sends, including WASD.",
])
y=block(y,"3. Confirm the inputs",[
    "In <b>OCS Keybindings</b>, select a device and view. Click <b>Detect input</b> and move one control. To correct it, choose <b>Forget detected input</b>. <b>Input Test</b> highlights active controls in red.",
    "In <b>Windows inputs</b>, use <b>Detect new input</b> for an axis, button or hat direction. <b>Detect axis direction</b> maps motion to a press. Xbox-mode triggers can share an axis.",
])
y=block(y,"4. Save or move your profile",[
    "Click <b>Save changes to profile</b>. Move a <b>.se2controls</b> file with <b>Profiles &gt; Export Profile</b>. On the new PC, use <b>Load Profile File</b> and <b>Match controllers</b>.",
])
finish(y)

y=header(4,"OCS Keybindings","Search, clear, and tune buttons, axes, and hats.","bindings")
y=block(y,"Buttons and keyboard",[
    "Choose <b>Start with an action</b> to search by action or input. Choose <b>Start with a control</b> to see compatible actions. Pick a device view such as <b>Base</b> and click a control label. The labels stay readable as the photo resizes. Use <b>Expand diagram</b> to hide the action list, then <b>Show actions</b> to bring it back.",
    "Select a single, double (within 350 ms) or long press (hold 0.6 s). Review any existing assignment, then click <b>Assign</b> or <b>Replace assignment</b>. Single presses fire immediately unless shared. For a key combination use <b>Send keyboard shortcut</b>.",
    "Use <a href='#mfd-navigation' color='#00667D'><u>Hold for ship Boost</u></a> to reuse the button on foot (page 14). <b>Clear</b> removes a binding. <b>Forget detected input</b> clears the learned control.",
])
y=block(y,"Custom Keybind Wizard",[
    "Use <b>Detect input</b>, press a key, button or hat direction and choose the press type. Pick <b>Direct binding</b> for one action.",
    "Name an <b>SE2 action sequence</b> or a <b>Keyboard &amp; OCS sequence</b>. Add steps and use <b>Set delay</b> for a wait before a step. Review, save and reuse it under <b>Custom</b>. Keep OCS open and SE2 focused.",
])
y=block(y,"Analog axes",[
    "Assign a full axis, adjust the deadzone and curve, or reverse it per function. On buttons, SE2 analog actions offer both signs. For <b>SelectAdjacentTile</b>, bind <b>Toolbar Left (+1)</b> and <b>Toolbar Right (-1)</b>.",
])
y=block(y,"Hats",[
    "Choose <b>Individual direction bindings</b> for a POV or <b>Custom analog axes</b> for a ministick. Detect each axis once. Bind the full axis or assign its directions separately.",
    "Use <b>Orbit Settings</b> for whole-hat camera orbit. Detect the center press separately. For third-person zoom, search for <b>Camera Distance</b>.",
])
y=draw("Click <b>Save changes to profile</b>. Bindings reload automatically. Restart SE2 after replacing the plugin.",y)

finish(y)

y=header(5,"Tobii and launch","Verify the tracking source before testing camera movement.","tobii")
y=block(y,"Direct Tobii",[
    "Calibrate Eye Tracker 5 with Tobii Experience, or Tracker 6 with Game Hub 5.0 or later. Keep Tobii Game Hub installed for its runtime. Open <b>Head Tracking</b>. In <b>Eye Tracker Setup</b>, select <b>Direct Tobii</b> and click <b>Start feed test</b>. Turn your head and look for changing yaw and pitch.",
    "Stop the feed test before launching SE2. Direct mode uses the installed Tobii runtime. If it attaches but no pose values appear, see <a href='#opentrack' color='#00667D'><u>OpenTrack on page 6</u></a>.",
    "For TrackIR, use the <a href='https://www.trackir.com/downloads/' color='#00667D'><u>official software download</u></a>. NaturalPoint requires the TrackIR app to be running before starting the game. SE2OCS does not yet receive TrackIR data.",
])
y=block(y,"Camera settings and shortcuts",[
    "Choose Ship, In Vehicle, On Foot, or All. <b>Apply tracking now</b> updates the active settings. <b>Keep as Draft</b> keeps edits in OCS until you save. Choose <b>Save changes to profile</b> to keep them across restarts.",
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
y=header(7,"Flight MFDs and Command Panel","Use separate displays or arrange up to four instruments on each panel.","mfd")
y=block(y,"Set up Command Panel",[
    "While <b>Waiting for SE2</b>, open <b>Options</b> for menu position, <b>Always on top</b> and FPS switching. Restore tabs with <b>Available screens</b> &gt; <b>Add</b>. Use <b>Save layout</b>, then <b>Load</b> and <b>Apply to profile</b> to share a layout.",
    "<b>Bridge</b> shows your ship, controls, resources and route. Drag to orbit, right-drag to pan and scroll to zoom. <b>View damage</b> lists faults. Only Play Test hosts can switch thrusters and landing gear in multiplayer.",
    "In <b>Command Panel Customizer</b>, choose <b>New screen</b> or <b>Customize a copy</b>. Use <b>Add panel</b> for <b>3D ship</b> or <b>Flight &amp; controls</b>. Drag a divider to resize. <b>Save design</b> updates every profile using it.",
    "<b>Button Panel</b> holds 24 buttons. Add several, then click <b>Done</b>. Drag to reorder or click to edit. Use <b>Keep active while held</b> for sustained input. Macros need SE2 focus.",
])
y=block(y,"Use Toolbar on foot or in a seat",[
    "Tap a row number or slot. Seated <b>Grid actions</b> show shortcuts. SE2 supplies mod icons when available. Toolbar, touch and Multiplayer Play Test support are experimental.",
    "On foot, search the right-hand library or swipe through categories. Hover or press to read the yellow name. <b>Use Tool</b> equips an item without editing slots. Hold <b>+</b>, slide to a variant and release. Release outside to cancel.",
    "In <b>Drag to Toolbar</b>, drop on a numbered slot and wait for SE2 to confirm. <b>Undo</b> restores the last drop if the slot still matches. The 0 slot stays reserved. Open <b>Toolbar States</b> to save a template (page 19).",
])
y=block(y,"Arrange MFDs and assign shortcuts",[
    "In <b>MFD Setup</b>, choose <b>Show All MFDs</b>. Drag a title to move or an edge to resize. Use <b>Lock Saved Layout for This Seat</b> or <b>Save Current Layout as New Seat Default</b>.",
    "<b>MFD Home</b> offers <b>Page buttons</b> and Borderless, Edge, Bridge or Vector bezels. Drag a divider or double-click to fit. In <b>MFD Bindings</b>, set Primary or Alternate for Toggle Flight MFDs or Toggle FPS Radar. Save to your profile.",
    "<b>Alt-Tab to OCS</b> for mouse control. Hidden panels release unused feeds. Other displays, cockpit LCDs and flight assists keep shared scans running. See <a href='#landing-assist' color='#00667D'><u>Landing Assist</u></a> for alignment.",
])
finish(y)

y=header(8,"Cargo, Systems, and Damage","Read storage, flight performance, and block condition.","mfd-systems")
y=block(y,"Cargo",[
    "<b>Ship Totals</b> adds each item across all reported inventories. Collapse the summary or expand a container for details. Filters only change the container list. Bulk capacity excludes personal and weapon storage.",
    "In Single Player or as host, the capacity bar covers transfer inventories on the active grid. <b>Connected Grids</b> shows locked grids and verified flows separately. <b>N/A</b> means no reading.",
    "Play Test guests can try a read-only list of inventories SE2 shares with the seated pilot. Totals may be incomplete. Check terminal access if no list appears.",
])
y=block(y,"Systems",[
    "<b>Speed Limiter</b> shows the grid setting. Bind <b>Toggle Speed Limiter (Control Seat / Cockpit)</b> in OCS Keybindings. Autopilot speed stays separate. Experimental in Play Test.",
    "Check mass, gravity, stopping distance and lift. <b>Mass OK</b> means the ship can sustain its current attitude. Changing attitude or regaining thrust may clear a lift warning. A crash warning means the ship may hit terrain before it can stop descending.",
    "Battery and hydrogen time-to-empty estimates depend on recent net drain. The selected game speed unit is used when verified. Mass and distance remain metric when no verified unit selection is available.",
    "Expand Landing Gear, Connectors, Rotors, Hinges, and Pistons to see the individual blocks. Rotor and hinge angles use degrees, and piston extension uses meters. Antenna and dampener states appear when available. Power, motion, lock, and attachment are separate states.",
])
y=block(y,"Damage",[
    "In <b>Command Panel &gt; Engineering</b>, choose <b>Top + Side</b> for both Damage views or enlarge <b>3D</b>, <b>Top</b> or <b>Side</b>. Bridge and Damage use measured glass angles when available and reported block bounds otherwise.",
    "On Damage and Boost, drag to orbit, right-drag to pan and scroll to zoom. Double-click a view or choose <b>Fit</b> to reset. Amber marks damage and red marks recent losses on Damage.",
    "If a hull scan takes too long, Damage labels the last complete reading for up to 2.5 seconds, then shows a waiting message. Other instruments keep updating. Changing seats clears the previous reading.",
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
    "Use the + and - buttons for detection range (100 m–20 km). Scroll over a point to zoom. Left-drag to rotate around it. <b>Right-drag</b> to pan. Double-click to reset. Stems show height relative to the ship. Read <b>Speed Limiter</b> beside <b>Ship Speed</b> in the footer, along with coordinates and location. Cockpit LCDs show speed at top right.",
])
y=block(y,"Radar Options",[
    "In <b>Radar Options</b>, choose colors, turn on <b>Ore names</b> and set rates from 5 to 60 Hz (default 20). Discovery looks for new contacts. Tracking updates detected grids, ore and GPS markers.",
])

finish(y)
y=header(10,"Home dashboard","Check your equipment, launch SE2 and follow the current session.","visuals")
capture = root / "ManualImages" / "home-station.png"
if capture.exists():
    screenshot = ImageReader(str(capture))
    image_width, image_height = screenshot.getSize()
    width = 516
    height = min(299, width * image_height / image_width)
    page.drawImage(screenshot, 48, y-height, width=width, height=height, preserveAspectRatio=True, anchor="c")
    y -= height + 17
y=block(y,"Before and during play",[
    "Use the left menu for profiles, tools, setup and help. In OCS Keybindings, click <b>Menu</b> to show it. <b>Launch SE2 Directly</b> uses the plugins shown. <b>Launch through SE2PL</b> uses the loader’s plugins.",
    "<b>MFD telemetry</b> shows actual and target rates. FPS motion is separate from large scans (10 or 15 Hz). Drag <b>All streams</b> to set 5–60 Hz. <b>Mixed</b> means rates differ.",
    "Click <b>Discord</b> beside <b>Donate to Development</b> to open the SE2OCS invite.",
])
y=block(y,"Appearance and sound",[
    "Choose a human, Android or Alien under <b>Engineer</b>. The bar above the footer saves your choice, <b>Disable Home Screen Animations</b>, <b>Mute Music</b> and volume per profile. New profiles start with a male human and 75% volume. SE2 pauses music and motion. See <b>About</b> for credits.",
])
y=draw("A cyan outline marks a dialog that needs to be closed before you can return to its parent window.", y)
finish(y)

y=header(11,"SE2 Keybinds and tracking","Use the action list to find assignment names and verify tracking.","visual-input")
y=draw("Edit native keyboard and mouse controls",y,"section")-7
y=example("binding-lookup",y,516,116,[(1,.47,.28),(2,.91,.28)],bindings_lookup)
y=numbered(y,[
    "Search by key or name. Try <b>Run</b> for Sprint or <b>Dock</b> for Park / Connect.",
    "Check for duplicates. Use <b>Change Primary</b> or <b>Change Secondary</b> to fix red conflicts.",
])
y=draw("<b>Save to SE2</b> writes native bindings when SE2 is closed. While playing, the plugin applies changes live or OCS queues them until exit. Green <b>Change Saved to SE2</b> confirms the file write.",y)-8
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
    "Read Ship Speed and Speed Limiter below the plane, with coordinates, Above Ground Level, planet, sector and system. A dash or Unavailable means SE2 did not report the value.",
])
y=draw("Custom MFD shortcut workflow",y,"section")-7
y=wizard_flow(y)
y=draw("Open <b>MFD Bindings</b> from OCS Keybindings or MFD Setup. Choose the display and action, record the input, review conflicts, then choose <b>Save changes to profile</b>.",y)
finish(y)

y=header(13,"Add custom hardware","Create a named layout for a controller that Windows can detect.","visual-custom")
y=draw("Open <b>Hardware Setup</b> and click <b>Add Custom Hardware</b>. Select a slot and controller, then click <b>Set up device</b>. Use <b>Test Feedback</b> to send a pulse and record whether you felt it.",y)-10
y=example("custom-hardware",y,496,285,[(1,.91,.043),(2,.260,.28),(3,.618,.242),(4,.845,.911)],custom_hardware,schematic_pins=[(1,.86,.13),(2,.40,.38),(3,.697,.28),(4,.73,.92)])
y=numbered(y,[
    "Give the layout a <b>Model name</b> so you can identify it in your profile.",
    "Review detected buttons, axes, and POV hats. Double-click a <b>Label</b> to rename it.",
    "Optionally choose a photo. Select an input row, then click that control in the photo to place its callout.",
    "Choose <b>Create hardware</b> to review the slot, then <b>Save hardware setup</b>. To save the whole profile immediately, choose <b>Save changes to profile</b> in the wizard.",
])
y=block(y,"Reuse the layout",[
    "In <b>Add Custom Hardware</b>, use <b>Export layout</b> or <b>Import layout</b> to share a <b>.se2device</b> file. After importing, click <b>Save hardware setup</b>, then assign controls in <b>OCS Keybindings</b>.",
])
finish(y)

y=header(14,"Boost, Radio and Docked","Use reserve thrust, follow broadcasts and check connected grids.","mfd-navigation")
y=block(y,"Boost",[
    "Group reserve thrusters as <b>Boost Thrusters</b> in SE2. On the <b>Boost</b> MFD, check <b>Enable Boost Thrusters</b>. In <b>OCS Keybindings</b>, select a key or button, check <b>Hold for ship Boost</b> and save your profile.",
    "Ship Boost needs Single Player or the Play Test host. Hold the button and command movement. Boost follows the throttle or stick. Release to stop. Disable Boost to restore normal control.",
    "Existing <b>Boost</b> bindings retain jetpack boost. To free all three presses on foot, clear Boost and check <b>Hold for ship Boost</b>. Bind <b>Take Control</b> separately.",
])
y=block(y,"Radio and Radar",[
    "Enable the antenna and select frequencies or <b>Select All Frequencies</b>. Blue squares show grid names and distances. <b>Add GPS Location</b> saves a broadcast’s position.",
    "Radar has independent Radio and GPS layer switches. Visible GPS waypoints use light-gray octagons. Frequency selections are saved by world in the active profile.",
])
y=block(y,"Docked  /  Connected Grids",[
    "Lock the connectors in SE2 and open <b>Docked</b>. Expand a grid to see its connector names and available power, oxygen and hydrogen readings. <b>N/A</b> means the game has no confirmed reading.",
    "To check what is stored on a connected ship, open <b>Cargo</b> and expand <b>Connected Grids</b>. For generation and storage on your own grid, open <a href='#grid-control' color='#00667D'><u>Grid Management &gt; Power Management</u></a> on page 15.",
])
y=block(y,"Switch displays while flying",[
    "In <b>MFD Setup &gt; MFD Bindings</b>, assign <b>Toggle Flight MFDs</b> for the seated set or <b>Toggle FPS Radar</b> for the on-foot display. Click <b>Save changes to profile</b>.",
    "Find your waypoints in <a href='#management' color='#00667D'><u>Player Management &gt; GPS</u></a> on page 19. See <a href='#autopilot' color='#00667D'><u>GPS Autopilot</u></a> on page 21 to fly to a waypoint.",
])
finish(y)

y=header(15,"Grid Management","Use Single Player or host the Play Test. Guests can use SE2’s terminal.","grid-control")
y=block(y,"Control Panel",[
    "Filter equipment or expand groups. Ctrl-click or Shift-click to select several rows for <b>Bulk rename</b>.",
    "On the ship map, left-drag to orbit, right-drag to pan and scroll to zoom. Double-click or choose <b>Fit map</b> to reset. <b>Reset View to Default</b> clears saved view preferences.",
])
y=block(y,"Ship and Station conversion (experimental)",[
    "In Single Player or as a Play Test host, sit on a grid you own with build access. Stop autopilot, movement and rotation. Guests see <b>Coming Soon</b>.",
    "Confirm <b>Convert to Station</b> or <b>Convert to Ship</b>. OCS saves either choice automatically for this grid and world. <b>Remember type</b> saves the current type without converting. Leave ports locked. Restoration waits for safe conditions. Play Test hosts must sit on that grid.",
])
y=block(y,"Power Management",[
    "Compare output by source with demand. Select blocks on the right to switch power or set batteries to <b>Charge</b>, <b>Auto</b> or <b>Discharge</b>.",
    "Power and gas include mechanical subgrids. They exclude ships linked only by connectors. See <b>Docked</b> for transfers.",

])
y=block(y,"LCD tools",[
    "Select a block and open <b>OCS LCD Options</b> for native settings and the image library. In Single Player, choose <b>Apply Local Image</b> to display your picture.",
    "See <a href='#cockpit-streams' color='#00667D'><u>Cockpit streams</u></a> on page 23 or the Grid Management guides for <a href='#lcd-images' color='#00667D'><u>LCD Images</u></a>, <a href='#lcd-logic' color='#00667D'><u>OCS-LCDs</u></a> and <a href='#lcd-videos' color='#00667D'><u>LCD Videos</u></a> on pages 27 to 29.",
])
y=block(y,"O2 / H2 Management and toolbars",[
    "Switch selected generators for both gases. Use <b>Add another LCD</b> for more gas or power screens.",
    "Choose <b>Configure toolbar</b>, a page and slot, a component or group and an action. Click <b>Assign</b> to save or <b>Clear slot</b> to remove it.",
])

finish(y)

y=header(16,"Landing Assist","Single Player and Multiplayer Play Test (experimental).","landing-assist")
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
    "Align the red <b>Grid Connector</b> crosshair with the blue ship crosshair. Drag to rotate both sights, <b>right-drag</b> to pan and scroll to zoom. Double-click to reset. The distance and angles stay fixed on screen. Aligned faces read 0°.",
    "Yellow <b>[LOCKABLE]</b> means SE2 permits locking. Green means aligned and <b>Ready to Lock</b>. Use SE2's connector control. If no target appears, check range or try <b>Automatic</b>. Play Test guests see only connectors SE2 sends to their client.",
])
y=block(y,"Limit thrust on approach",[
    "Check <b>Enable Landing Thrust Limit Assist</b>. Enter a whole percentage from <b>1 to 100</b> (default <b>5%</b>). Press <b>Enter</b> or click away to save. Both switches and the limit follow this grid in your profile. <b>Esc</b> cancels. Turning assist off keeps the value. Only maneuvering thrust near an eligible connector is limited. Gravity support and boost continue. Assign a toggle on this page or in <b>MFD Bindings</b>.",
])
y=block(y,"Save settings",[
    "<b>Landing Assist MFD Options</b> saves colors, the yellow cue and the rate (5 to 60 Hz, default 20) per grid. Use <a href='#cockpit-streams' color='#00667D'><u>Stream to Cockpit</u></a> to show the crosshairs on an LCD.",
])
finish(y)

y=header(17,"Grid Cargo Manager","Set container rules in Single Player or as a Play Test host (experimental).","cargo-manager")
y=block(y,"Select and configure a container",[
    "While seated, select your grid or a mechanical subgrid and a container. <b>Rename Container</b> changes its in-game name. Assign categories or items, or choose <b>Player Managed</b> for manual transfers. Wait for <b>Changes to Container Saved</b>.",
    "Profiles remember selections and expanded categories. <b>Reset View to Default</b> keeps sorting rules and Control Panel settings. <b>Conveyors - OK</b> confirms a connection, but filters can block routes. For <b>No Conveyors Connected</b>, check the conveyor path.",
])
y=block(y,"Start and stop sorting",[
    "<b>Enable Cargo Sorting on Grid</b> sorts dedicated cargo containers, even while unseated or with OCS closed. Check the status above the rules if nothing moves. Disabling keeps rules. Enabled docked grids can still use eligible containers.",
])
y=block(y,"Set stocking quotas",[
    "If both containers accept iron ore, use <b>Set Stocking Target</b> on one to pull from the other. OCS preserves the source’s target. Leave both targets blank to keep stock in place. <b>All</b>, <b>None</b> and <b>Player Managed</b> have no quotas.",
])
y=block(y,"Grid Production Manager (experimental)",[
    "Check machines for automation. Ctrl or Shift selects rows. Progression uses unlocked machines and parts for unlocked blocks. Creative lists all supported recipes.",
    "<b>Save and Start</b> orders shortages. <b>Pause</b> keeps queues. Select <b>Start Stream</b> or <b>Add another LCD</b>. Enabled plans and LCDs resume on load. <b>Stop Stream</b> restores the display.",
])
y=block(y,"None and All · Offloading and overflow",[
    "<b>None</b> offloads to matching storage, then reachable unfiltered storage with room. Without a route or space, cargo stays put. Lock a connector to offload a docked mining ship.",
    "<b>All</b> accepts overflow. OCS does not pull items into it. Normal conveyor pulls still work. In-game sorter direction and filters take priority.",
])
finish(y)
y=header(18,"Topo Radar and Docking View","Survey the terrain and line up two connectors.","topo")
y=draw("Topo Radar",y,"section")-8
figure_top = y
page.drawImage(str(root / "ManualImages" / "topo-ship-blue.png"), 356, y-173, width=208, height=173,
               preserveAspectRatio=True, anchor="c")
draw("Example at 34 m above ground", y-178, "small", left=356, width=208)
for item in [
    "Scroll over a point to zoom (0.25–64×). Left-drag to orbit it. <b>Right-drag</b> to pan. The chevron marks the bow of your blue and white 3D hull. <b>Set Default View</b> saves this view for new grids.",
    "The horizon shows pitch (+ nose up), bank (L/R), height above ground (<b>AGL</b>), speed and gravity in g. A dash means no reading.",
    "Command Panel Topo Radar follows the first enabled Topo MFD’s docking mode. No horizon in space or docking. Double-click empty space to reset. <b>Reset Topo View</b> restores defaults."
]:
    y=draw(item,y,width=292)-8
y=min(y,figure_top-195)-6
y=draw("Ranges (500 m or 1–10 km, plus 100 m in space) save separately for space and gravity. Contours mark 20 m. Stations are blue, ships teal and cave hints red. <b>(SAFE ZONE)</b> covers the grid.",y)-5
y=draw("Double-click a rock for <b>Detailed Asteroid Scan</b> or use <b>Detail Scan</b> for the nearest. <b>Previous</b> and <b>Next</b> move the cyan ring and scan number. Scans switch or clear after 15 s out of range.",y)-5
y=draw("<b>Show Ore Hotspots</b> enables Radar’s <b>Ore</b> filter. Green labels mark contacts. Amber ? means possible ore. Choose Solid, Contour, Wireframe or <b>Heatmap</b>. Green to yellow to red shows rising ore estimates or, in Play Test, detector clusters only.",y)-5
y=draw("<b>Add Asteroid GPS</b> marks the nearest sampled surface. Name it and click <b>Save GPS</b>. Play Test supports copying only. Topo range does not extend ore detection.",y)-9
y=block(y,"Docking View",[
    "<b>Auto Docking View</b> finds ports within <b>Docking range</b> (20–5,000 m). For continuous use, select <b>Manual Docking View</b> then <b>Enter Docking View</b>. A green diamond marks your port, a dot the target.",
    "<b>Topo Radar Options</b> sets hull transparency and rate (5–60 Hz, default 20). <b>Hull estimate</b> shows bounds. <b>Partial</b> scans can miss blocks or rock. Check clearance visually.",
    "Scroll over a point to zoom. Left-drag or use a hat to orbit. <b>Right-drag</b> to pan. Dragging pauses scans. <b>Set Default View</b> saves the seat view per MFD or Command Panel. Double-click empty space to restore it.",
])

finish(y)
y=header(19,"Player Management","Check your suit, manage GPS points and reuse toolbar layouts across saves.","management")
y=block(y,"Live Status",[
    "Check health, suit reserves, jetpack, dampeners, radio, lights and ammo. A dash means no reading. Charts cover 30 seconds of speed and altitude. Time totals count only activity OCS observed.",
])
y=block(y,"GPS and Home",[
    "In Single Player, choose <b>Add Current Position</b> or enter coordinates with <b>Add GPS Point</b>. <b>Edit</b> renames or moves a point. <b>Remove</b> also deletes it in SE2. Search by name or sector. <b>All</b> clears filters.",
    "Toggle markers individually, by group or with <b>Show All in Game</b> and <b>Hide All in Game</b>. On a visible GPS, <b>Set as Home</b> stores the destination for this player, profile and save. Use <b>Clear Home</b> to remove it.<br/>See <a href='#autopilot' color='#00667D'><u>Take Me Home</u></a> on page 21.",
    "In Play Test, <b>Send to Players</b> shares through the faction GPS list (experimental). Show shared Home markers in SE2 before flying.",
])
y=block(y,"Toolbar States",[
    "Open <b>Toolbar States</b> from Command Panel or Player Management. <b>Save Toolbar State</b> captures your personal rows. Named templates are shared across profiles on this PC. The unsaved SE2 copy follows in-game edits.",
    "In <b>Customizer</b>, choose <b>New</b> or <b>Open SE2 copy</b>. Drag items onto slots. <b>Keep in game</b> preserves a slot. <b>Save As</b> creates another template. <b>Apply to SE2</b> asks before replacing your personal layout.",
    "In another save, choose a set and preview each page. Select <b>Load Toolbar State</b> and <b>Back Up and Load</b>. Leave the toolbar alone until SE2 confirms. Load <b>Before last load</b> to undo.",
    "Empty slots clear. Blueprints, unavailable blocks and cockpit controls are skipped. Reload a set to repair blank icons. Multiplayer Play Test support is experimental.",
])
y=block(y,"History, notes and the on-foot display",[
    "Check <b>Session History</b>, <b>Exploration Journal</b> or <b>Death Log</b>. Create a Visit GPS or Recovery GPS. See <a href='#notes' color='#00667D'><u>Personal Notes</u></a> and <a href='#faction' color='#00667D'><u>Faction Manager</u></a> for notebooks. <b>Show FPS MFD</b> opens <a href='#visual-fps' color='#00667D'><u>FPS Radar</u></a> (page 24).",
])
finish(y)
y=header(20,"Bindings, settings, and logs","Review the active profile and find diagnostic files.","binding-review")
y=block(y,"Ship controls",[
    "Bind <b>Grid Power</b> or <b>Ship Thrusters</b> to toggle, on or off. Gear locks ready pads or releases locked ones. AutoLock is separate. Gear and thrusters affect your grid only (Single Player or Play Test host).",
])
y=block(y,"Review Bindings",[
    "<b>Review Bindings</b> lists duplicates, including unsaved changes.",
    "To detect a toggle position, move into it from a different position. A VIRPIL OFF center requires a configured virtual button.",
])
y=block(y,"Open your profile folders",[
    "Open <b>Profiles</b> for backups and <b>About Profiles</b>. Keep controller slots on a new PC. For load errors, open <b>Show compatibility details</b>.",
])
y=block(y,"App settings and updates",[
    "Use the left menu in <b>App Settings</b> to jump to a section. In <b>Appearance</b>, enable <b>Keep SE2 audio playing while an OCS window has focus</b> and select <b>Save changes</b>. Other apps keep SE2’s normal behavior.",
    "On Home, <b>All streams</b> sets this profile’s discovery, tracking, Topo and Landing Assist rates plus FPS Radar across profiles. Or click <b>Optimize stream rates</b> and <b>Save changes</b>.",
    "<b>How rates are calculated</b> explains how CPU, RAM and graphics set the rate. The lowest estimate wins. Keen’s minimum maps to 33% (23 Hz) and recommended to 67% (42 Hz) of the 5–60 Hz range. Check <b>Received / Target</b> if SE2 stutters.",
    "Click the update indicator to compare versions (page 2). It pulses for updates while SE2 is closed.",
])
y=block(y,"Find logs after a stutter",[
    "In <b>App Settings &gt; Diagnostics</b>, use <b>Open Latest Log Folder</b> or <b>Browse Log Folders</b> for game and desktop logs. Include the incident time and game edition in your report.",
    "Use <b>Submit Feedback or Bug Report</b> in the sidebar to open the SE2OCS feedback form.",
])
finish(y)
y=header(21,"GPS Autopilot","Experimental in Single Player and Multiplayer Play Test. Stay ready to take over.","autopilot")
y=block(y,"Check a route before departure",[
    "Bind <b>Take Control</b>. Choose space clearance and upright heading in <b>Autopilot Settings</b>.",
    "Set <b>Maximum Autopilot Speed</b> (5-300 m/s). Press Enter or <b>Apply</b> to change it in flight.",
    "Select a GPS. <b>Check route</b> estimates gravity, thrust and reserves. <b>Engage Autopilot</b> starts flight. Stay seated for close approaches. Land manually. For docked starts see <a href='#auto-dock' color='#00667D'><u>Docking Manager</u></a> on page 32.",
    "<b>Set as Home</b> saves a GPS. <b>Take Me Home</b> reveals it and flies if checks pass (Single Player or host).",
    "Play Test guests must stay seated with dampeners on. Check fuel and power in SE2.",
    "In <b>Faction rendezvous</b>, select a teammate, click <b>Check</b> then <b>Fly to player</b>. OCS brakes on contact loss.",
])
y=block(y,"Keep control",[
    "Thrust or <b>Take Control</b> ends seated guidance. OCS ignores pitch, yaw and roll. <b>CANCEL AUTOPILOT</b> brakes first. Allow room to level in gravity.",
    "OCS checks crossing grids and tight clusters, aims to stay 10 km from hostiles and slows for arrival. Without a clear view of the GPS, it can search for a path through a hangar or tunnel. It may stop short.",
    "On approach, each new obstruction or reroute gets up to 3 minutes. Repeated scans share that time. Within 1 km, OCS waits up to 25 seconds for unrelated ships. Farther out it reroutes.",
    "Single Player and hosts can coast in space. Stay seated with walking off for directional braking on GPS descents. <b>Face direction of travel</b> keeps the nose forward unless a safe turn helps with urgent braking.",
    "Leaving the seat brakes unless <b>Continue while I walk aboard</b> is on (Single Player). Walking or jetpacking beyond <b>Pilot separation distance</b> from the nearest block triggers braking (1-2000 m, default 200 m).",
    "<b>Escape Gravity</b> works without GPS. It flies 5–180 seconds beyond gravity (default 30).",
])
y=block(y,"Optional crew alerts",[
    "<b>Find sound blocks</b> lets you assign up to eight alerts per grid and profile (page 29). Hosts use SE2 sounds. Detour and return calls are at least 20 seconds apart.",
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
    "<b>Remove from List</b> removes the entry from both edition lists and leaves the DLL on disk.",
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
    "<b>Text pages</b> include Systems, Cargo, Mining, Docked (Connected Grids), Radio and Combat. Use <b>Previous Page</b> and <b>Next Page</b> in the picker to change the text on the LCD.",
])
y=block(y,"Move, replace or stop a feed",[
    "Changing desktop pages or hiding MFDs leaves the feed running. In <b>Manage Cockpit Stream</b>, <b>Move Stream</b> frees the old LCD. <b>Replace Stream</b> takes over the new one. <b>Move &amp; Replace</b> does both.",
    "Standing up restores the previous contents of graphical screens. Return to the same seat and profile to resume a saved assignment. Use <b>Stop Stream</b> to remove it.",
])
finish(y)

y=header(24,"FPS MFD visual guide","Coverage depends on the surfaces SE2 reports.","visual-fps")
for x, filename, caption in [(48, "fps-equipment-detail.png", "Damage and a disconnected tee at 10 m"), (312, "fps-tunnel.png", "Tunnel cutaway at 60 m")]:
    capture = ImageReader(str(root / "ManualImages" / filename))
    frame(x, y-196, 252, 196)
    page.drawImage(capture, x, y-196, width=252, height=196, preserveAspectRatio=True, anchor="c")
    draw("<b>"+caption+"</b>", y-202, left=x, width=252)
y -= 229
y=block(y,"Open and adjust FPS Radar",[
    "Show or hide FPS MFD in Player Management or MFD Home. Set 10–100 m (default 20). Scroll to zoom, drag to orbit or right-drag to pan. <b>Save View</b> keeps it. Double-click to reset. Dragging or hiding pauses scans.",
    "<b>FPS Radar Options</b> sets the bezel and rate (5–60 Hz). Large scans cap at 10–15 Hz. <b>Grid transparency</b> saves automatically per profile. <b>Show damaged blocks</b> makes damaged or unfinished blocks blink light yellow by default. You can change the color. Projections stay hidden.",
    "Play Test (experimental) tracks confirmed faction members in cyan. Labels show distance and arrows indicate above or below.",
])
y=numbered(y,[
    "The engineer walks or hovers. Blue jets indicate thrust. The oxygen tank turns red at zero.",
    "Stations start steel blue and ships teal. Each grid shows up to 8,192 blocks inside 10 m and 8,192 farther out. Zoom in for machinery detail. Where SE2 only provides a box, shapes are schematic. Check clearances in game.",
    "Green dots mark storage and yellow diamonds mark access. Equipment colors identify tanks, cargo and other devices along conveyors. Disconnected runs pulse red. Red edge flashes point toward hits.",
])
finish(y)

y=header(25,"Personal Notes","Player Management  /  Personal Notes","notes")
page.drawImage(str(root / "ManualImages" / "personal-notes.png"),48,y-219,width=516,height=219,preserveAspectRatio=True,anchor="c")
y=block(y-233,"Choose a notebook",[
    "Each profile has one notebook per save. <b>Game save</b> switches notebooks, even offline. Use <b>Refresh Saves</b> to find new ones. OCS autosaves locally. <b>Ctrl+S</b> saves immediately.",
])
y=block(y,"Link to an LCD",[
    "In Single Player or as a Play Test host on your grid (experimental), sit down and select <b>Current Save</b> and <b>Link to LCD</b>. Choose a free screen and click <b>Link LCD</b>. Future autosaves are public.",
    "This PC shows fonts, sizes, colors and lists on pages that turn every 10 seconds. Others see scrolling text. Unloaded grids catch up on return. Sit and choose <b>Unlink LCD</b> to restore the prior text.",
])
y=block(y,"Format and move notes",[
    "Select text to format it, make a list or <b>Strike</b> a completed task. <b>Export</b> saves an RTF copy. <b>Import</b> replaces the selected notebook.",
    "Notes stay in %APPDATA%\\SpaceEngineers2\\VkbHosas\\PersonalNotes. Export them separately when moving profiles. See <a href='#faction' color='#00667D'><u>Faction Manager</u></a> for sharing.",
])
finish(y)

y=header(26,"Faction Manager","Player Management  /  Faction Manager  /  Experimental Multiplayer Play Test","faction")
page.drawImage(str(root / "ManualImages" / "faction-notes.png"),48,y-210,width=516,height=210,preserveAspectRatio=True,anchor="c")
y=block(y-224,"Set up shared notes",[
    "Use the same Multiplayer Play Test save, faction and OCS build. The host selects an online <b>Faction Owner</b> and clicks <b>Designate</b>. The nominee must accept. Use <b>Transfer</b> to change owners.",
    "Everyone can edit while the owner is online. Click <b>Save Notes</b> and wait for confirmation. The owner’s PC keeps the master copy. Offline copies are read-only.",
    "If someone saves first, <b>Export</b> your draft, <b>Reload</b> and merge the edits. Imported drafts stay private until saved.",
])
y=block(y,"Display shared notes",[
    "The host can use <b>Link to LCD</b> on a host-owned grid (page 25). Only confirmed revisions sync. The host sees formatted pages. Other players can read the native LCD text. Single Player uses Personal Notes.",
])
y=block(y,"Send a separate copy",[
    "Under <b>Personal Notes</b>, click <b>Share Note</b> and choose an online member. Open <b>Inbox</b> to copy messages to your notebook. Keep formatted notes under 32 KB. Back up important work before testing.",
])
finish(y)

def lcd_example(name):
    page.drawImage(str(root / "ManualImages" / (name + ".png")),48,336,width=516,height=306,
                   preserveAspectRatio=True,anchor="c")
    return 318

header(27,"LCD Images","Grid Management  /  Apply local pictures in Single Player (experimental).","lcd-images")
y=lcd_example("lcd-images")
y=block(y,"Fit a wide image to a smaller screen",[
    "Use <b>Add Folder</b>, <b>Import Images</b> or drop a PNG or JPEG into <b>LCD Images</b>. Decline copying to keep the file in <b>Load History</b>. In SE2, sit on the grid. In OCS, choose the image and <b>Target LCD</b>, then click <b>Prepare for LCD</b>.",
    "<b>Fit</b> keeps the full picture. <b>Fill</b> crops the sides. Zoom and reposition the preview to keep important details visible.",
])
y=block(y,"Apply and save",[
    "Select <b>Apply Local Image</b> to replace the rotation. Check the front of the LCD and save the world. <b>Export LCD PNG</b> is optional. No Mod SDK is required for local display.",
    "Keep the generated image files on this PC. SE2 saves the reference. Other players do not receive the picture automatically.",
])
finish(y)

header(28,"OCS-LCDs","Grid Management  /  Build a status board once and reuse it across your fleet.","lcd-logic")
page.drawImage(str(root / "ManualImages" / "lcd-logic.png"),48,439,width=322,height=196,
               preserveAspectRatio=True,anchor="c")
page.drawImage(str(root / "ManualImages" / "lcd-source.png"),378,439,width=186,height=196,
               preserveAspectRatio=True,anchor="c")
y=block(424,"Choose exactly what to monitor",[
    "While seated, click <b>New Setup</b> and double-click <b>Working blocks</b>. Click <b>Pick blocks</b>, search for equipment and check the blocks to monitor. Searching keeps your selections. Click <b>Apply Selection</b>.",
    "Pick up to 64 blocks or use <b>Name contains</b> or <b>SE2 group</b>. Pick renamed or moved blocks again. Coordinates distinguish duplicate names.",
    "Choose <b>Group summary</b>, <b>Individual blocks</b> or <b>Summary + blocks</b> where available. Working counts online blocks. Battery averages charge. Cargo and tanks use combined capacity.",
])
y=block(y,"Preview and apply",[
    "Drag rows into order, add bars or alerts and preview up to 24 rows. Search by SE1 command.",
    "<b>Save Setup</b> stores a reusable copy. <b>Load Setup</b> opens a saved design. Choose a <b>Target LCD</b> and click <b>Apply to LCD</b>. <b>Live</b> updates text while seated. <b>Stop &amp; restore</b> returns the prior text and style.",
    "Live text works in Single Player and on Play Test hosts’ own grids (experimental). Check guest visibility. <b>Styled image</b> is a local Single Player snapshot that replaces the rotation and clears text.",
])
finish(y)

header(29,"LCD Videos and Audio Panel","Grid Management  /  Local video and audio in Single Player (experimental).","lcd-videos")
for left,image in [(48,"lcd-video"),(310,"audio-panel")]:
    page.drawImage(str(root / "ManualImages" / (image + ".png")),left,490,width=254,height=152,
                   preserveAspectRatio=True,anchor="c")
y=478
y=block(y,"Prepare a four-second loop",[
    "Use <b>Add Folder</b> or <b>Import Videos</b>. Click <b>Refresh</b> to rescan a folder. Pick a video and powered <b>Target LCD</b>. Drag the playhead or click <b>Restart</b> to start at frame one.",
    "Select <b>Fit</b> or <b>Fill &amp; crop</b>. Four seconds at 24 fps uses 96 frames. Choose 12 fps to halve the frame count. <b>Loop preview</b> controls desktop playback.",
])
y=block(y,"Set the sound and apply",[
    "Choose <b>None · Silent</b> or an idle sound block for a <b>Start cue</b>. Movie audio plays in the desktop preview only.",
    "<b>Apply Loop to LCD</b> replaces text and images. Save the world and keep the files for playback after a restart.",
])
y=block(y,"Audio Panel  /  Built-in and custom alerts (experimental)",[
    "Pick a voice under <b>Built-in alerts</b> and click <b>Preview</b>. Crew is voice only. Computer and Classic add a chime. Use <b>Add Folder</b> to browse or <b>Import Audio</b> for MP3, WAV, OGG or FLAC clips up to 32 MB each.",
    "Choose a powered block and click <b>Assign to Block</b>. For an SE2 sound, <b>Overwrite</b> replaces its playlist and stops looping. <b>Cancel</b> keeps it. <b>Unassign</b> restores it unless you chose new sounds in SE2.",
    "Test <b>Play on Block</b> within 100 m. <b>Crew alerts</b> save per grid and profile. <b>Block default</b> uses the assigned clip or SE2 playlist. In Single Player an empty block uses Crew · Male. Hosts use SE2 sounds (experimental). Obstacle cues are separate from <b>Enemy detected</b>.",
])
finish(y)

header(30,"Grid Project Manager","Plan one deck and save estimates in your active profile.","grid-projects")
page.drawImage(str(root/"ManualImages"/"grid-project.png"),64,346,width=484,height=306,preserveAspectRatio=True,anchor="c")
y=block(340,"Build an estimate",[
    "Name your <b>Open</b> or <b>Enclosed</b> project. Add blocks and quantities. Enter dimensions in metres or click <b>Auto-Size</b>. Use negative watts for generators.",
    "<b>Space only</b> reserves room for equipment you plan to recover. The space stays empty on paste. OCS skips that equipment’s materials, ore, power and conveyor connections.",
    "<b>Platform Height</b> adds 2.5 m blocks at corners for uneven ground. <b>Airlock</b> adds a second door and entry room to an enclosed plan. Check the seals and operate the doors yourself.",
])
y=block(y,"Save a project or start a copy",[
    "In <b>Blueprint/Layout Editor</b>, <b>Apply Layout</b> updates the planner. <b>Save Layout</b> saves to your profile. New blocks wait beside the plan. Reducing a count removes staged copies first."
    "To reuse a project, open it and choose <b>Save As</b>. Enter a new name and click <b>Save Copy</b>. You continue editing the copy. <b>Save as Template</b> stores a reusable plan. Partial totals omit unknown costs.",
])
finish(y)

header(31,"Blueprint/Layout Editor","Edit rooms, floor tiles, roof panels and walking routes.","grid-layout")
page.drawImage(str(root/"ManualImages"/"grid-layout.png"),48,431,width=270,height=195,preserveAspectRatio=True,anchor="c")
y=draw("Change the outline",625,"section",left=332,width=232)-6
for detail in [
    "In <b>Rooms</b>, click inside a room. Check the highlight, then click <b>Delete Room</b> to remove its contents, floor and roof. Shared walls stay.",
    "In <b>Floor</b> or <b>Roof</b>, choose <b>Add</b> or <b>Remove</b>. Click a 0.5 m tile or drag a rectangle. Each layer changes independently.",
    "<b>Adjust exterior walls</b> follows floor edges. To do it later, click <b>Rebuild exterior</b>. Move equipment clear of cuts first.",
]:
    y=draw(detail,y,left=332,width=232)-8
y=block(min(y,418),"Edit the deck",[
    "<b>Add Equipment</b> → <b>Place on Map</b>. Drag to move, <b>Ctrl+drag</b> to copy, <b>R</b> to rotate. Drag outside to stage. Amber items outside or crossing walls stay in the estimate but are skipped on copy.",
    "<b>Edit Footprint</b> resizes in 0.5 m steps. Click <b>Update Size</b> to keep placements that fit. <b>Rebuild rooms</b> resets edits. Enclosed decks can have an <b>Entrance airlock</b> and a <b>Glass</b> roof.",
    "In <b>Walls</b>, drag to draw or move walls. Doors and windows snap to walls. Right-click to delete.",
    "Drag a <b>Walking Path</b> to bend it. <b>Auto Route</b> resets the 1.5 m route. Hover over orange dashes to see obstructions. You can still copy.",
    "<b>Undo</b> or <b>Ctrl+Z</b> reverses up to 20 edits. In <b>Recent Layouts</b>, choose one of the last 10 applied or saved designs and click <b>Recall Layout</b> to open a draft.",
])
y=block(y,"Copy to SE2  /  Experimental",[
    "Choose <b>Apply Layout</b> or <b>Save Layout</b>. With the matching Single Player plugin, <b>Copy to SE2</b> replaces the grid clipboard. Press <b>Ctrl+V</b> in SE2 and position the lowest corner.",
    "Creative can place a finished grid. Verify welding in a Survival test save. The limit is 30,000 blocks and 256 m per axis. Check the copy hint for unsupported parts.",
])
finish(y)

y=header(32,"Docking Manager","Single Player and Play Test hosts   /   Experimental","auto-dock")
y=block(y,"1   Choose receiving ports",[
    "Parked ships and stations qualify. Use accessible ports on your own or a faction grid. Play Test treats non-hostile players as teammates. The Multiplayer Play Test host must own the departing ship. Guests can use Landing Assist.",
    "To enable a port, sit on its grid. Open <b>Grid Management &gt; Docking Manager</b>. Choose each port, set <b>Enable this connector</b> and click <b>Save receiving port</b>.",
])
y=block(y,"2   Pair the two connectors",[
    "Under <b>Departing ship</b>, click <b>New destination</b>. Choose both ports, name the trip and click <b>Save destination</b>. If a route matches another save, review the pair and save it in this world.",
    "While locked, choose <b>Set Docking Position</b> to teach the angle or <b>Reset orientation</b> to clear it.",
])
top=y
page.drawImage(str(root/"ManualImages"/"autopilot-docking.png"),48,top-178,width=247,height=178,preserveAspectRatio=True,anchor="n")
y=draw("3   Fly the approach",top,"section",left=312,width=252)-7
for line in [
    "Choose a destination. <b>Check dock</b> previews the flight without unlocking. Choose <b>Autopilot &amp; Dock</b> and stay seated.",
    "Start stopped with one lock and a clear exit. OCS can enable thrusters and dampeners, unlock and wait for the ship to settle. It rechecks clearance before lifting.",
    "<b>CANCEL AUTOPILOT</b> brakes. <b>Take Control</b> returns manual control.",
]:
    y=draw(line,y,left=312,width=252)-9
y=block(min(y,top-178)-10,"4   Let OCS choose a port at a GPS",[
    "<b>Auto-dock near GPS</b> checks hull fit at enabled ports within 500 m. Saved pairs come first, then distance. No berth means a stop. In Single Player, return to the original seat after walking.",
    "A blocked final turn can stop the ship immediately. Use <b>CANCEL AUTOPILOT</b> if needed. Assign <b>Docking Complete</b> in <b>Crew alerts</b> to hear confirmation after both ports lock.",
])
finish(y)

def support_group(y, title, rows, color):
    page.setFillColor(colors.HexColor(color))
    page.roundRect(48,y-24,516,24,4,fill=1,stroke=0)
    page.setFillColor(colors.white)
    page.setFont("Helvetica-Bold",12)
    page.drawString(58,y-16,title)
    y-=27
    for i,(label,anchor,detail) in enumerate(rows):
        key=f"<b>{label}</b>"
        if anchor:
            key=f"<a href='#{anchor}' color='#00667D'>{key}</a>"
        height=max(Paragraph(text,styles["roadmap-body"]).wrap(width,720)[1]
                   for text,width in [(key,134),(detail,352)])+5.5
        page.setFillColor(paper if i%2==0 else colors.HexColor("#F6F9FB"))
        page.rect(48,y-height,516,height,stroke=0,fill=1)
        draw(key,y-3,"roadmap-body",58,134)
        draw(detail,y-3,"roadmap-body",202,352)
        y-=height
    return y-7

y=header(33,"Current Features waiting for Support and Function through SE2",
         "Single Player and Multiplayer Play Test   /   Select a teal topic for details.","support")
y=draw("These limits reflect the data and permissions available to OCS today. Some require more OCS work. Play Test features are experimental. Future SE2 support is unconfirmed.",y+13,"intro")-8
y=support_group(y,"1. Partial functionality",[
    ("Cargo and grid data","mfd-systems","Guests can try the read-only Cargo MFD. Inventory totals, power readings and docked grid data may be incomplete."),
    ("Autopilot and docking","autopilot","Guests can try seated GPS flight, Escape Gravity and faction rendezvous. Take Me Home, alerts and auto-docking need the host. Walking aboard requires Single Player."),
    ("Grid controls and Boost","grid-control","In Play Test, Control Panel, Ship and Station conversion, cargo sorting, stocking and reserve thruster Boost need the host."),
    ("Radar and ore","topo","Play Test shows nearby faction members on FPS Radar. Topo labels detected ore. Only Single Player adds estimates beyond detector range."),
    ("GPS and toolbars","management","Play Test copies asteroid coordinates. Save the GPS in SE2. Toolbar sets skip blueprints, unavailable blocks and seat controls."),
    ("Notes and OCS-LCDs","notes","Only the host can link an owned LCD in Play Test. Others see native text. Note fonts, sizes and colors appear on the linking PC."),
    ("LCD readings","lcd-logic","Switches, numbers and details need readable controls. Oxygen covers tanks. Mixed center and right alignment is approximate in live text."),
    ("Cockpit streams","cockpit-streams","In Play Test, only the OCS pilot sees Radar, Topo and Landing Assist graphics. Other players see the previous screen."),
    ("Media and sound","lcd-videos","Custom images, styled snapshots, video and imported sound clips are local to Single Player. Play Test hosts can use native SE2 alerts."),
    ("Project layouts","grid-layout","Plan offline. Copy to SE2 needs the Single Player plugin. Recovery-only equipment reserves space and is omitted from the paste."),
],"#075B63")
y=support_group(y,"2. Non Functional at this time",[
    ("Access Remote Grid",None,"Disabled until OCS can verify the antenna link and permission to control the remote grid."),
    ("OCS-LCDs readings","lcd-logic","Jump drive charge and charge time, vent pressure, oxygen farm output and block custom data lack usable readings."),
    ("TrackIR input","tobii","Direct TrackIR input is unavailable. OCS supports OpenTrack over UDP.<br/><b>Tobii Eye Tracker is functional and supported.</b>"),
    ("Movie soundtracks","lcd-videos","The preview plays movie audio. A sound block can play a start cue, but cannot play a synchronized soundtrack through OCS."),
],"#794313")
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

y=header(34,"Building Tools and Help","Home  /  In-game Tools  /  Building Tools & Help","building-tools")
y=block(y,"Pick a block or deposit supplies",[
    "In build mode, aim at a real block and use <b>Shift + Middle Click</b> to copy its type, size, color and orientation. SE2 must allow the block. Sampling does not place it or change your toolbar slots.",
    "Aim at a highlighted inventory port. <b>Alt + Middle Click</b> deposits ores, refined materials and parts. In <b>Auto-Deposit</b>, choose which groups to transfer. Ammo, weapons, tools and bottles start unchecked.",
])
y=block(y,"Build Planner",[
    "<b>Ctrl + Shift + Middle Click</b> adds the held block. Aim at unfinished construction to track the parts still needed there. Set <b>Blocks per addition</b> before queuing repeated blocks.",
    "At an inventory port, use <b>Ctrl + Alt + Middle Click</b> to collect missing parts. An empty list uses the held block. Keep aiming until the transfer finishes. Return for another trip if space or stock runs out.",
    "A normal pull clears fully supplied entries. <b>Ctrl + Alt + Double Middle Click</b> requests ten sets and keeps the plan. Double press means two taps within 320 ms.",
    "<b>Clear Build Planner</b> drops the list and leaves inventory alone. The plan belongs to this play session. If a new build is not tracked, aim at the unfinished block and add it.",
])
y=block(y,"Change shortcuts",[
    "Choose <b>Change keybind</b> and press a key or middle or side mouse button. Hold Ctrl, Alt or Shift for combinations. Check <b>Double press</b> for two taps. Esc cancels. Use <b>Reset to default</b> to restore an assignment.",
    "<b>Review Bindings</b> lists shared controls and possible modifier overlaps. SE2 also uses plain Middle Click for paint. Test your bindings on a spare block.",
    "Experimental in Single Player and Multiplayer Play Test. Inventory access and transfers depend on SE2. Air Tightness is a preview only.",
])
finish(y)

def draw_roadmap(standalone=False):
    header(35, "Roadmap", "Plans for OCS. Some depend on future SE2 capabilities.", "roadmap", standalone=standalone)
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






