using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenPoint = System.Windows.Point;

namespace VkbHosasControl;

internal sealed partial class FpsRadarWindow
{
    private sealed partial class ScanSurface
    {
        private (double Yaw, double Pitch, EngineerModel Model, int Oxygen, bool CloseUp)? lastSuit;
        private readonly BitmapSource?[] stride = new BitmapSource?[StrideFrames+1];
        private readonly BitmapSource?[] pack = new BitmapSource?[5];
        private JetMode lastBurn;
        private static readonly int[] Ceramic = Material(222,235,246), Joint = Material(40,54,70),
            Rim = Material(104,129,149), Glass = Material(11,35,55), Beacon = Material(82,233,255),
            Cobalt = Material(37,106,246), Crimson = Material(225,54,49),
            SafetyYellow = Material(255,183,9), OceanTeal = Material(0,191,185),
            Emerald = Material(12,124,80), Forest = Material(6,69,49), Jade = Material(34,157,93),
            Wine = Material(162,13,48), Oxblood = Material(91,6,26), BlackSuit = Material(25,26,34),
            Lime = Material(196,220,85), Leaf = Material(145,177,46), Moss = Material(77,113,28),
            DarkJade = Material(11,87,49), Mint = Material(66,186,109),
            Pupil = Material(4,22,15), Amber = Material(245,211,62);
        private static int[] Material(int r, int g, int b) => Enumerable.Range(0,256)
            .Select(i => unchecked((int)0xff000000) | (Math.Min(255, i*r/179)<<16) |
                (Math.Min(255, i*g/179)<<8) | Math.Min(255, i*b/179)).ToArray();

        // Cache one stride and the resting pose for just the current view and suit.
        internal void DrawEngineer(DrawingContext drawing, ScreenPoint feet, double yaw, double pitch,
            double scale, EngineerModel model, int step, int oxygen, JetMode jet = JetMode.Off, double seconds = 0)
        {
            double size = 2.4 * scale;
            double hover = jet == JetMode.Off ? 0 : .105 + .034*Math.Sin(seconds*Math.Tau*.75);
            var target = new Rect(feet.X-size/2, feet.Y-(.96+hover)*scale*Math.Cos(pitch)-size/2, size, size);
            drawing.DrawImage(EngineerPose(yaw, pitch, model, step, oxygen, jet, (int)(seconds*16)%4, size>210), target);
        }

        internal BitmapSource EngineerPose(double yaw, double pitch, EngineerModel model, int step, int oxygen = -1,
            JetMode jet = JetMode.Off, int flicker = 0, bool closeUp = false)
        {
            bool alien = model is EngineerModel.AlienMale or EngineerModel.AlienFemale;
            if (!alien) oxygen = -1;
            if (lastSuit != (yaw,pitch,model,oxygen,closeUp))
            {
                Array.Clear(stride);
                Array.Clear(pack);
                lastSuit = (yaw,pitch,model,oxygen,closeUp);
            }
            bool flying = jet != JetMode.Off, firing = jet > JetMode.Hover;
            if (firing && jet != lastBurn)
            {
                Array.Clear(pack,1,4);
                lastBurn = jet;
            }
            var poses = flying ? pack : stride;
            int poseIndex = !flying ? step+1 : firing ? 1+(flicker & 3) : 0;
            if (poses[poseIndex] is { } cached) return cached;
            Begin(new Rect(0,0,384,384), 4);
            bool walking = !flying && step >= 0;
            double phase = Math.Tau * step / StrideFrames;
            double swing = walking ? Math.Sin(phase) : 0, lift = walking ? Math.Cos(phase) : 0;
            // Lower the hips as the planted leg reaches out. Keep the sole level.
            double bob = -.71*(1-Math.Cos(.35*swing));
            double pivot = 0, offsetY = 0, offsetZ = 0, sin = 0, cos = 1;
            void Hinge(double height, double angle, double forward = 0, double up = 0)
            {
                pivot = height;
                offsetY = forward;
                offsetZ = up;
                (sin,cos) = Math.SinCos(angle);
            }
            double sn = Math.Sin(yaw), cs = Math.Cos(yaw), sp = Math.Sin(pitch), cp = Math.Cos(pitch);
            bool android = model is EngineerModel.AndroidMale or EngineerModel.AndroidFemale;
            bool slim = model is EngineerModel.Female or EngineerModel.AndroidFemale or EngineerModel.AlienFemale;
            // Both aliens have green skin. Keep their exposed face and hands
            // independent of the suit finish, including in the walking poses.
            var skin = slim ? Leaf : Jade;
            var ridges = slim ? Lime : Mint;
            var skinShadow = slim ? Moss : DarkJade;
            var armor = slim ? Wine : Emerald;
            var shade = slim ? Oxblood : Forest;
            var undersuit = slim ? BlackSuit : Joint;
            var accent = model switch
            {
                EngineerModel.AndroidMale => SafetyYellow,
                EngineerModel.AndroidFemale => OceanTeal,
                EngineerModel.Female => Crimson,
                EngineerModel.AlienMale or EngineerModel.AlienFemale => armor,
                _ => Cobalt
            };
            bool redSuit = model == EngineerModel.Female;
            double shoulder = alien ? (slim ? .25 : .331) : redSuit ? .255 : slim ? .285 : .336;
            double nozzle = alien ? (slim ? .147 : .201) : android ? .169 : redSuit ? .148 : .19;
            double waist = slim ? .152 : .186, hips = slim ? .219 : .209;

            if (alien)
            {
                // Layered flight suit with a jointed waist and overlapping chest plates.
                Part(0,0,.91,hips,.141,.148,undersuit,true);
                Part(0,0,1.12,slim ? .136 : .207,.144,.229,undersuit,true);
                Part(0,0,.978,hips+.012,.159,.046,Rim);
                Part(0,.152,.976,.071,.025,.035,Joint);
                Part(0,0,1.311,shoulder-.052,.16,.211,undersuit,true,flare:.22);
                for (int i=0; i<3; i++)
                {
                    double w=(slim ? .076 : .147)+.022*i;
                    Part(0,.108,1.052+.094*i,w,.071,.076,shade,true,flare:.3);
                    Part(0,.133,1.068+.094*i,w,.065,.067,armor,true,flare:.38);
                    for(int edge=-1;edge<=1;edge+=2)
                        Part(edge*w*.44,.179,1.038+.094*i,w*.22,.015,.034,Rim,true,splay:edge*w*.42,sweep:-.008);
                }
                for (int s=-1; s<=1; s+=2)
                {
                    Part(s*(shoulder-.117),.114,1.359,.047,.045,.162,Joint,true,splay:s*.031);
                    Part(s*(shoulder-.103),.149,1.436,.039,.014,.032,Ceramic);
                    Part(s*(hips-.023),0,.89,.054,.149,.083,armor,true,splay:-s*.036);
                    double x=s*(slim ? .096 : .12);
                    Part(x,.118,1.351,slim ? .107 : .129,slim ? .133 : .079,.103,shade,true,splay:s*.019);
                    Part(x,.14,1.372,slim ? .107 : .145,slim ? .128 : .079,.091,armor,slim,splay:s*.027);
                    Part(s*.131,slim ? .248 : .197,1.387,.041,.011,.013,Beacon);
                    Part(s*.109,slim ? .197 : .162,1.428,.057,.018,.037,Ceramic,true,splay:s*.069,sweep:-.039);
                    Part(s*.109,slim ? .205 : .17,1.422,.055,.017,.033,shade,true,splay:s*.07,sweep:-.038);
                }
                Part(0,.143,1.412,.09,.072,.065,armor,true);
                Part(0,.207,1.417,.033,.012,.009,Beacon);
                AlienHelmet();
                Jetpack();
            }
            else if (android)
            {
                // An exposed actuator core between the two hard shells.
                Part(0,0,.892,hips,.142,.114,Joint);
                Part(0,.116,.931,hips,.058,.061,accent);
                Part(0,0,1.094,waist-.032,.123,.16,Joint);
                for (int i=0; i<3; i++)
                    Part(0,.112,1.01+i*.078,.094,.033,.03,Rim);
                Part(0,0,1.319,shoulder-.04,.162,.166,Joint,flare:.13);
                Part(0,.068,1.331,shoulder-.065,.144,.14,accent,slim,flare:.19);
                Part(0,.199,1.336,.072,.025,.054,Joint);
                Part(0,.222,1.339,.052,.009,.014,Beacon);
                Part(0,0,1.49,.128,.127,.123,Joint);
                Part(0,0,1.493,.134,.132,.026,Rim);
                // Exposed charge bars identify the androids from the default rear view.
                Part(0,-.195,1.293,.161,.104,.224,Joint);
                Part(0,-.287,1.3,.12,.039,.173,accent);
                Part(0,-.327,1.3,.083,.015,.137,Glass);
                for (int i=-1; i<=1; i++)
                    Part(0,-.344,1.3+i*.075,.063,.009,.018,Beacon);
                for (int side=-1; side<=1; side+=2)
                {
                    Part(side*(waist-.034),0,1.074,.031,.058,.152,Rim,splay:side*.042);
                    Part(side*.167,-.199,1.3,.041,.089,.164,accent);
                    Part(side*(shoulder-.138),.11,1.354,.07,.064,.116,accent,slim,splay:side*.038);
                }
                AndroidHead();
            }
            else if (redSuit)
            {
                // A close-fitting segmented shell, a narrow seal and flared hip guards.
                Part(0,0,.886,.222,.156,.132,Joint,true);
                Part(0,-.024,.91,.212,.151,.106,Ceramic,true,flare:-.23);
                Part(0,0,1.069,.143,.136,.215,Joint,true);
                Part(0,0,.988,.18,.155,.058,Joint,flare:-.18);
                Part(0,.139,.98,.068,.028,.033,Rim);
                Part(0,.167,.98,.038,.009,.012,Beacon);
                Part(0,0,1.107,.148,.143,.116,Ceramic,flare:.10);
                Part(0,.137,1.103,.034,.012,.101,Crimson,flare:.15);
                Part(0,.004,1.329,.211,.15,.202,Ceramic,true,flare:.18);
                Part(0,.081,1.309,.211,.15,.142,Ceramic,true,flare:.11);
                Part(0,.111,1.318,.046,.129,.148,Crimson,true);
                Part(0,.196,1.205,.085,.025,.031,Glass,sweep:.029);
                Part(0,.223,1.207,.043,.009,.009,Beacon);
                Part(0,0,1.485,.161,.155,.077,Joint);
                Part(0,0,1.521,.173,.164,.025,Rim);
                // Streamlined helmet with a tapered chin, swept cheek guards and inset visor.
                Part(0,-.021,1.714,.183,.208,.21,Ceramic,true,flare:.16);
                Part(0,-.017,1.773,.065,.217,.156,Crimson,true);
                Part(0,.08,1.713,.184,.16,.147,Joint,true,flare:.23);
                Part(0,.108,1.716,.178,.146,.128,Glass,true,flare:.3);
                Part(-.038,.232,1.767,.081,.016,.009,Beacon,true);
                Part(0,.151,1.586,.122,.071,.05,Ceramic,flare:.22);
                Part(0,.218,1.586,.057,.015,.02,Joint);
                Part(0,-.204,1.682,.099,.028,.037,Joint);
                Part(0,-.23,1.681,.057,.009,.009,Beacon);
                // Tapered pack with a red split backplate and recessed spine.
                Part(0,-.187,1.287,.165,.103,.22,Joint,flare:.17);
                Part(0,-.264,1.291,.134,.073,.207,Ceramic,flare:.19);
                Part(0,-.33,1.306,.048,.014,.132,Glass);
                for (int i=0;i<3;i++) Part(0,-.344,1.29+.036*i,.027,.008,.008,Beacon);
                for(int s=-1;s<=1;s+=2)
                {
                    Part(s*.183,-.018,1.713,.033,.077,.069,Joint,true);
                    Part(s*.204,-.018,1.713,.021,.062,.057,Crimson,true);
                    Part(s*.222,-.018,1.713,.009,.035,.033,Ceramic,true);
                    Part(s*.13,.125,1.617,.033,.061,.066,Ceramic,true,splay:s*.017,sweep:-.059);
                    Part(s*.132,.145,1.41,.027,.032,.105,Joint,splay:s*.027,sweep:-.04);
                    Part(s*.139,.175,1.421,.031,.017,.031,Rim,sweep:-.014);
                    Part(s*.164,.078,1.086,.018,.04,.114,Crimson,splay:s*.025);
                    Part(s*.184,-.01,.892,.062,.143,.111,Ceramic,true,splay:-s*.031);
                    Part(s*.213,0,.885,.034,.138,.086,Crimson,true,splay:-s*.028);
                    Part(s*.082,-.309,1.304,.04,.029,.172,Crimson,splay:s*.035,flare:.19);
                    Part(s*nozzle,-.241,1.271,.051,.069,.207,Rim);
                    Part(s*nozzle,-.24,1.386,.056,.072,.064,Crimson);
                }
            }
            else
            {
                // Pressure suit, waist seal, chest shell, harness and utility belt.
                Part(0,0,1.1, waist,.157,.30, Joint);
                Part(0,0,.88, hips,.171,.144, Rim);
                Part(0,0,.976, hips+.014,.18,.055, Joint);
                Part(0,.163,.97, .088,.038,.046, Ceramic);
                Part(0,0,1.077,waist+.009,.159,.058,Rim);
                Part(0,.008,1.303, shoulder-.064,.188,.208, Ceramic,flare:.20);
                Part(0,.043,1.139,.139,.138,.106,Ceramic,flare:.24);
                Part(0,.183,1.315,.061,.026,.19,accent);
                Part(0,.201,1.245,.112,.017,.043,Joint);
                Part(0,.219,1.248,.070,.01,.012,Beacon);
                Part(0,0,1.505,.196,.181,.06,Joint);
                Part(0,0,1.543,.197,.181,.029,Rim);

                // Life support with a recessed battery, two tanks and illuminated gauge.
                Part(0,-.218,1.263, .208,.122,.257, Joint);
                Part(0,-.284,1.455,.171,.085,.052,Rim);
                Part(0,-.283,1.063,.161,.079,.057,Rim);
                Part(0,-.295,1.262, .155,.082,.228, Ceramic);
                Part(0,-.356,1.258, .116,.033,.186, accent);
                Part(0,-.382,1.286, .09,.018,.068, Joint);
                Part(0,-.399,1.305, .07,.01,.018, Beacon);
                for (int slot=0; slot<3; slot++)
                    Part(0,-.383,1.162+.029*slot,.067,.013,.008,Joint);
                // A rounded helmet, wraparound smoked visor and side comms.
                Part(0,0,1.726,.213,.229,.207,Ceramic,true);
                Part(0,0,1.788,.087,.226,.154,accent,true);
                Part(0,.132,1.727,.213,.14,.138,Joint,true);
                Part(0,.152,1.727,.203,.131,.117,Glass,true);
                Part(0,.119,1.605,.158,.113,.044,Ceramic);
                Part(0,.208,1.604,.086,.033,.028,Joint);
                Part(0,-.184,1.711,.126,.044,.047,Joint);
                Part(0,-.223,1.713,.064,.014,.013,Beacon);
                Part(-.047,.26,1.779,.097,.015,.012,Beacon,true);
                for (int s=-1; s<=1; s+=2)
                {
                    Part(s*.196,-.005,1.715,.038,.10,.093,Joint,true);
                    Part(s*.221,-.005,1.715,.023,.067,.062,accent,true);
                    Part(s*.238,-.005,1.715,.009,.033,.034,Beacon,true);
                }
            }

            // Share the same ground-relative gait across every model. Pivot each
            // forearm at its moving elbow, then each lower leg at its moving knee.
            for (int side=-1; side<=1; side+=2)
            {
                double a = side*shoulder, leg = side*(slim ? .128 : .146);
                if (model == EngineerModel.Male)
                {
                    Part(side*.19,-.259,1.263,.055,.08,.225,Rim);
                    Part(side*.19,-.26,1.41,.056,.082,.039,accent);
                    Part(side*(shoulder-.149),.119,1.319,.029,.038,.181,Joint,splay:side*.032);
                    Part(side*(shoulder-.149),.151,1.291,.037,.016,.035,Rim);
                    Part(side*(hips-.007),-.019,.953,.062,.101,.082,Joint);
                    Part(side*(hips+.028),.031,.951,.034,.064,.037,Rim);
                    Part(side*.19,-.264,1.147,.058,.078,.028,Joint);
                }
                if (!alien)
                {
                    double x=side*nozzle;
                    Part(x,-.252,1.144,.068,.09,.097,Joint);
                    Part(x,-.253,1.076,.064,.073,.034,Rim,flare:-.17);
                    Part(x,-.253,1.05,.053,.062,.019,Glass);
                    Part(x,-.253,1.038,.045,.053,.01,Pupil);
                }
                double arm = flying ? -.22 : -.46*side*swing;
                Hinge(1.42, arm);
                if (alien)
                {
                    double cap=slim ? .087 : .134;
                    Part(a+.026*side,0,1.282,cap*.78,.093,.17,Joint,true,splay:-.026*side);
                    Part(a+.031*side,0,1.285,cap*.80,.096,.076,shade,true,splay:-.015*side);
                    Part(a,0,1.381,cap+.006,.139,.096,Rim,true,splay:-.023*side);
                    Part(a,0,1.409,cap+.009,.146,.101,shade,true,splay:-.029*side);
                    Part(a,-.01,1.451,cap,.137,slim ? .061 : .085,armor,slim,splay:-.032*side);
                    if (!slim)
                    {
                        Part(a+.042*side,0,1.333,cap*.91,.142,.047,Rim,splay:-side*.012);
                        Part(a+.04*side,0,1.346,cap*.95,.145,.051,armor,splay:-side*.021);
                    }
                    Part(a+side*cap,0,1.388,.018,.057,.042,Joint,true);
                    Part(a+side*(cap+.012),0,1.388,.012,.042,.01,Beacon,true);
                    Part(a+.04*side,0,1.179,cap*.75,.094,.078,Joint,true);
                }
                else if (android)
                {
                    Part(a,0,1.271,.068,.078,.171,Joint);
                    Part(a+side*.026,0,1.31,.071,.085,.082,Rim);
                    Part(a,0,1.412,slim ? .103 : .139,.151,.105,accent,slim,splay:-side*.036);
                    Part(a+.021*side,0,1.361,slim ? .10 : .133,.152,.025,slim ? Ceramic : Joint);
                    Part(a+side*.021,0,1.18,.084,.087,.075,Joint,true);
                    Part(a+side*.086,0,1.18,.025,.053,.052,Rim,true);
                    Part(a+side*.108,0,1.18,.01,.026,.027,Beacon,true);
                    Part(a+side*.061,-.066,1.285,.019,.022,.104,Ceramic);
                    Part(a+side*(slim ? .11 : .141),0,1.417,.021,.07,.048,Joint,true);
                    Part(a+side*(slim ? .127 : .158),0,1.417,.008,.054,.012,Beacon);
                }
                else if (redSuit)
                {
                    Part(a+.012*side,0,1.29,.07,.089,.177,Joint,true,splay:-.01*side);
                    Part(a,0,1.387,.098,.119,.116,Ceramic,true,splay:-.024*side);
                    Part(a,0,1.421,.101,.12,.089,Crimson,true,splay:-.028*side);
                    Part(a+side*.094,0,1.401,.016,.055,.033,Ceramic,true);
                    Part(a+side*.021,0,1.273,.069,.085,.074,Ceramic,true);
                    Part(a+side*.026,0,1.18,.064,.076,.068,Joint,true);
                }
                else
                {
                    Part(a,0,1.284,.094,.119,.181,Joint,true);
                    Part(a,-.004,1.397,.124,.146,.128,Ceramic,true,splay:-side*.035);
                    Part(a+side*.014,-.002,1.431,.121,.144,.096,accent,true,splay:-side*.037);
                    Part(a+side*.018,0,1.248,.092,.103,.082,Ceramic,true);
                    Part(a+side*.023,0,1.186,.084,.096,.081,Joint,true);
                    Part(a+side*.123,0,1.387,.022,.052,.036,Joint,true);
                    Part(a+side*.142,0,1.387,.009,.035,.011,Beacon,true);
                }
                Hinge(1.18, arm + (flying ? .87 : walking ? .22 : 0), .24*Math.Sin(arm), .24*(1-Math.Cos(arm)));
                if (alien)
                {
                    double size=slim ? .78 : 1;
                    Part(a+side*.055,.026,1.02,.08*size,.092,.164,shade,splay:-.019*side,flare:.22);
                    Part(a+side*.083,.038,1.051,.058*size,.087,.118,armor,true);
                    Part(a+side*.119,.027,1.065,.021*size,.041,.069,shade,true);
                    Part(a+side*.134,.027,1.065,.01,.015,.042,Beacon);
                    Part(a+side*.065,.045,.91,.077*size,.088,.026,Rim);
                    Part(a+side*.065,.045,.881,.071*size,.083,.024,Joint);
                    double hand = a+side*.067;
                    Part(hand,.064,.819,.064*size,.072*size,.088,skin,true,splay:-side*.009);
                    Part(hand-side*.046*size,.112,.797,.02*size,.025*size,.049,skin,true,sweep:-.011);
                    for (int finger=-1; finger<=1; finger++)
                    {
                        double tip=.718+.013*Math.Abs(finger);
                        Part(hand+side*(.009-.008*finger),.071+finger*.043*size,tip+.029,
                            .021*size,.021*size,.054,skin,true,splay:side*.012);
                        Part(hand-side*.014,.079+finger*.043*size,tip-.014,.016*size,.018*size,.028,
                            ridges,true,splay:side*.012);
                    }
                }
                else if (android)
                {
                    Part(a+side*.04,.03,1.03,.064,.084,.133,Rim);
                    Part(a+side*.052,.03,1.04,slim ? .077 : .098,.112,.097,accent,slim,flare:.12);
                    Part(a+side*.04,.063,.92,.06,.071,.063,Joint);
                    Part(a+side*.046,.068,.848,.073,.085,.065,Rim);
                    Part(a+side*.071,.068,.852,.059,.079,.054,accent);
                    Part(a+side*.045,.078,.79,.049,.068,.039,Joint,true);
                    Part(a+side*.052,.043,.963,.081,.094,.024,Joint);
                    Part(a+side*.049,.136,1.063,.034,.014,.045,Glass);
                    Part(a+side*.049,.15,1.064,.02,.009,.029,Beacon);
                    for(int finger=-1; finger<=1; finger++)
                        Part(a+side*.053,.079+.046*finger,.758+.01*Math.Abs(finger),.031,.019,.041,
                            Rim,splay:.012*side);
                }
                else if (redSuit)
                {
                    Part(a+side*.035,.029,1.046,.068,.082,.136,Ceramic,sweep:-.028,flare:.18);
                    Part(a+side*.086,.033,1.054,.033,.073,.111,Crimson,true,sweep:-.028);
                    Part(a+side*.044,.055,.933,.063,.076,.026,Joint);
                    Part(a+side*.044,.061,.907,.059,.071,.016,Rim);
                    Part(a+side*.046,.072,.85,.05,.069,.067,Joint,true);
                    Part(a+side*.076,.073,.856,.028,.054,.042,Ceramic,true);
                    for (int finger=-1; finger<=1; finger++)
                        Part(a+side*.046,.072+.036*finger,.797,.025,.018,.04,Joint,true,splay:side*.012);
                }
                else
                {
                    Part(a+side*.04,.026,1.043,.091,.101,.14,Ceramic,sweep:-.03,flare:.115);
                    Part(a+side*.094,.04,1.058,.05,.086,.104,accent,true,sweep:-.026);
                    Part(a+side*.045,.061,.927,.081,.091,.03,Joint);
                    Part(a+side*.045,.062,.896,.078,.087,.024,Rim);
                    Part(a+side*.046,.072,.84,.065,.083,.076,Joint,true);
                    Part(a+side*.087,.081,.85,.036,.066,.049,Ceramic,true);
                    for(int finger=-1; finger<=1; finger++)
                        Part(a+side*.052,.074+.047*finger,.787,.039,.023,.043,Joint,true,splay:.015*side);
                    Part(a+side*.009,.135,.829,.027,.04,.05,Rim,true);
                }
                double knee = Math.Max(0,side*lift);
                double thigh = .35*side*swing + .48*knee, shin = .35*side*swing - .56*knee;
                if (flying)
                {
                    // Relax the feet and stagger the knees without cycling the legs.
                    thigh = .35 + side*.21;
                    shin = -.56 + side*.11;
                }
                double kneeY = .36*Math.Sin(thigh), kneeZ = .36*(1-Math.Cos(thigh));
                Hinge(.86,thigh);
                if (alien)
                {
                    double thighWidth = slim ? .092 : .122;
                    Part(leg,0,.686,thighWidth,.126,.234,undersuit,true,sweep:-.034,flare:.19);
                    Part(leg,.008,.694,thighWidth,.129,.155,slim ? BlackSuit : shade,true,sweep:-.046,flare:.16);
                    Part(leg+side*.062,.027,.706,slim ? .043 : .071,.101,.141,armor,true,sweep:-.049);
                    Part(leg,.043,.589,thighWidth-.009,.115,.023,Rim);
                    Part(leg+side*thighWidth,.015,.721,.015,.049,.014,Rim);
                }
                else if (android)
                {
                    Part(leg,0,.694,.085,.094,.194,Joint);
                    Part(leg,.014,.704,slim ? .096 : .113,.12,.12,accent,slim,flare:.13);
                    Part(leg+side*.058,.02,.578,.027,.038,.071,Rim);
                    Part(leg,-.063,.586,.044,.035,.096,Rim);
                    Part(leg,.129,.722,.038,.012,.062,Joint);
                    Part(leg,.139,.746,.026,.009,.009,Ceramic);
                    Part(leg+side*.086,.006,.802,.033,.08,.072,Rim,true);
                }
                else if (redSuit)
                {
                    Part(leg,0,.683,.093,.114,.221,Joint,true,flare:.29);
                    Part(leg,.005,.728,.106,.125,.142,Ceramic,true,flare:.20);
                    Part(leg+side*.081,.023,.711,.027,.106,.128,Crimson,true,splay:side*.019);
                    Part(leg,-.064,.653,.079,.049,.076,Joint,true,flare:.2);
                    Part(leg,0,.577,.082,.107,.021,Rim);
                }
                else
                {
                    Part(leg,0,.69,.105,.133,.218,Joint,true);
                    Part(leg,.009,.708,.106,.131,.158,Ceramic,true,flare:.17);
                    Part(leg+side*.074,.027,.703,.047,.107,.117,accent,true);
                    Part(leg,.015,.602,.097,.121,.033,Rim);
                }
                Hinge(.50,shin,kneeY,kneeZ);
                if (alien)
                {
                    // Raised heel, rear hock and forward-reaching toes.
                    Part(leg,.05,.496,.091,.099,.091,Joint,true);
                    Part(leg,.121,.496,slim ? .067 : .089,.065,.085,armor,true);
                    Part(leg,.182,.497,.052,.016,.019,Rim,true);
                    Part(leg,-.02,.388,.085,.105,.157,shade,true,sweep:.088);
                    Part(leg,-.059,.364,slim ? .076 : .101,.088,.124,armor,true,sweep:.062);
                    Part(leg,-.082,.263,.078,.093,.046,Rim,true);
                    Part(leg,-.041,.204,.07,.086,.116,Joint,true,sweep:-.064);
                    Part(leg,-.023,.18,.074,.079,.046,shade,sweep:-.024);
                }
                else if (android)
                {
                    Part(leg,.01,.5,.102,.099,.085,Joint,true);
                    Part(leg,.097,.5,.066,.046,.056,accent);
                    Part(leg,0,.316,.071,.087,.164,Rim);
                    Part(leg,.03,.352,slim ? .081 : .101,.092,.117,accent,slim,flare:.12);
                    Part(leg+side*.059,-.039,.285,.023,.046,.107,Joint);
                    Part(leg,-.079,.295,.037,.03,.129,Ceramic);
                    Part(leg,.121,.351,.021,.011,.066,Joint);
                    Part(leg+side*.089,.009,.499,.019,.052,.051,Rim,true);
                    Part(leg,0,.209,.088,.11,.025,Joint);
                }
                else if (redSuit)
                {
                    Part(leg,0,.498,.079,.102,.09,Joint,true);
                    Part(leg,.086,.483,.079,.061,.089,Crimson,true,flare:.16);
                    Part(leg,.13,.49,.06,.027,.061,Ceramic,true);
                    Part(leg,-.013,.322,.075,.1,.17,Ceramic,flare:.24);
                    Part(leg,-.024,.381,.082,.113,.049,Crimson,flare:.14);
                    Part(leg,-.09,.322,.046,.041,.089,Crimson,true,sweep:-.025);
                    Part(leg,.005,.213,.071,.087,.028,Joint);
                }
                else
                {
                    Part(leg,.014,.502,.1,.126,.093,Joint,true);
                    Part(leg,.115,.514,.081,.066,.084,Rim,true);
                    Part(leg,.159,.514,.063,.029,.06,Ceramic,true);
                    Part(leg+side*.01,-.01,.329,.102,.116,.153,Ceramic,flare:.135);
                    Part(leg+side*.01,-.012,.376,.111,.126,.034,accent);
                    Part(leg+side*.01,-.013,.243,.096,.117,.026,Joint);
                }
                Hinge(.15,flying ? -.43 : 0,kneeY+.35*Math.Sin(shin),kneeZ+.35*(1-Math.Cos(shin)));
                if (alien)
                {
                    Part(leg,.023,.072,.106,.138,.069,Joint,true);
                    Part(leg,.041,.101,.097,.129,.079,armor,true);
                    for (int toe=-1; toe<=1; toe++)
                    {
                        Part(leg+toe*.073,.139,.061,.039,.105,.054,skin,true,splay:-toe*.014);
                        Part(leg+toe*.078,.219,.045,.031,.041,.032,ridges,true);
                    }
                }
                else if (android)
                {
                    Part(leg,0,.146,.094,.108,.094,Joint);
                    Part(leg,.045,.053,.112,.173,.041,Joint);
                    Part(leg,.103,.104,.11,.124,.054,accent,slim);
                    Part(leg,.21,.094,.071,.019,.02,Rim);
                    Part(leg,-.113,.107,.073,.021,.043,accent);
                    Part(leg,.047,.021,.111,.169,.016,Rim);
                }
                else if (redSuit)
                {
                    Part(leg,.015,.141,.073,.093,.091,Joint);
                    Part(leg,.05,.068,.087,.154,.046,Joint);
                    Part(leg,.093,.11,.087,.12,.061,Ceramic,true,sweep:-.057);
                    Part(leg,.05,.032,.091,.159,.023,Rim);
                    Part(leg,-.078,.131,.066,.034,.049,Crimson);
                }
                else
                {
                    Part(leg+side*.012,.012,.152,.098,.116,.106,Joint);
                    Part(leg+side*.012,.065,.072,.109,.179,.04,Joint);
                    Part(leg+side*.012,.113,.119,.108,.135,.068,Ceramic,true,sweep:-.041);
                    Part(leg+side*.012,.065,.038,.115,.183,.026,Rim);
                    Part(leg+side*.012,-.097,.137,.076,.028,.043,accent);
                }
                Hinge(0,0);
            }
            if (alien) ClearVisor();
            if (firing) Exhaust();
            var pose = FinishEngineer(closeUp);
            RenderOptions.SetBitmapScalingMode(pose, BitmapScalingMode.HighQuality);
            pose.Freeze();
            poses[poseIndex] = pose;
            return pose;

            // Project tapered blue-white plumes in the same camera as the suit.
            // Depth test against the pack and limbs so an orbit hides the far jet.
            void Exhaust()
            {
                double length = (flicker & 3) switch { 0=>.55, 1=>.46, 2=>.59, _=>.51 };
                for (int s=-1; s<=1; s+=2)
                {
                    double x=s*nozzle;
                    double y=alien ? -.237 : -.253;
                    switch (jet)
                    {
                        case JetMode.Rise: Plume(x,y,1.035,0,0,-1); break;
                        case JetMode.Descend: Plume(x,y,1.50,.38*s,-.32,.72); break;
                        case JetMode.Forward: Plume(x,y-.04,1.08,.13*s,-.85,-.54); break;
                        case JetMode.Reverse: Plume(x,y,1.06,.48*s,.77,-.58); break;
                        case JetMode.Left when s==1:
                        case JetMode.Right when s==-1: Plume(x,y,1.075,.91*s,-.15,-.43); break;
                    }
                }

                void Plume(double x,double y,double z,double dx,double dy,double dz)
                {
                    double right = x*cs-y*sn, ahead=x*sn+y*cs, h=z-.96;
                    double x0=192+160*right, y0=192-160*(h*cp+ahead*sp);
                    double ax=160*length*(dx*cs-dy*sn), ay=-160*length*(dz*cp+(dx*sn+dy*cs)*sp);
                    double d0=1-(ahead*cp-h*sp)*.19, dd=-length*((dx*sn+dy*cs)*cp-dz*sp)*.19;
                    int top=Math.Max(0,(int)Math.Min(y0,y0+ay)-19), bottom=Math.Min(height,(int)Math.Max(y0,y0+ay)+20);
                    int left=Math.Max(0,(int)Math.Min(x0,x0+ax)-19), rightEdge=Math.Min(width,(int)Math.Max(x0,x0+ax)+20);
                    for (int iy=top;iy<bottom;iy++)
                    for (int ix=left;ix<rightEdge;ix++)
                    {
                        double u=ix+.5-x0, v=iy+.5-y0;
                        double t=Math.Clamp((u*ax+v*ay)/Math.Max(1,ax*ax+ay*ay),0,1);
                        int i=iy*width+ix;
                        if (depth[i]>d0+dd*t+.006) continue;
                        double r2=(u-ax*t)*(u-ax*t)+(v-ay*t)*(v-ay*t);
                        double w=9-6*t;
                        double q=r2/(w*w);
                        if(q>=4) continue;
                        double hot=Math.Clamp(1.6-3*q-t*2,0,1);
                        double alpha=(1-t*t)*Math.Min(1,Math.Max(0,1-1.7*q)+.34*(1-q*.25));
                        uint rgb=(uint)pixels[i];
                        uint dst=255-(uint)(alpha*255);
                        uint tint=(uint)((int)(36+200*hot)<<16|(int)(161+93*hot)<<8|255);
                        uint color=((rgb&0xff00ff)*dst+(tint&0xff00ff)*(255-dst))>>8&0xff00ff;
                        color|=((rgb&0xff00)*dst+(tint&0xff00)*(255-dst))>>8&0xff00;
                        pixels[i]=(int)((255-dst+((rgb>>24)*dst+127)/255)<<24|color);
                    }
                }
            }

            void AndroidHead()
            {
                double w = slim ? .168 : .198;
                Part(0,.02,1.678,w-.014,.163,.138,accent,slim,flare:.23);
                Part(0,0,1.758,w,.191,.151,Joint,slim);
                Part(0,-.022,1.823,w+.004,.196,.106,accent,slim,sweep:-.025);
                Part(0,.044,1.781,w,.17,.077,accent,slim);
                Part(0,.14,1.738,w-.009,.092,.064,Glass);
                Part(0,.222,1.74,w-.035,.014,.014,Beacon);
                Part(0,.128,1.645,w-.062,.086,.048,accent,slim);
                Part(0,.17,1.591,w-.105,.028,.018,Joint);
                for (int s=-1; s<=1; s+=2)
                {
                    // Silver swept-back fins distinguish the teal silhouette in orbit.
                    if (slim)
                    {
                        Part(s*.129,-.104,1.827,.033,.1,.107,Ceramic,true,sweep:-.15);
                        Part(s*.149,-.12,1.781,.026,.08,.082,OceanTeal,true,sweep:-.135);
                    }
                    else
                        Part(s*.082,-.102,1.893,.027,.101,.037,Joint);
                    Part(s*w,-.035,1.726,.034,.093,.089,Rim,true);
                    Part(s*(w+.028),-.035,1.726,.018,.068,.067,Glass,true);
                    Part(s*(w+.044),-.035,1.726,.009,.039,.04,Beacon,true);
                }
            }

            void Jetpack()
            {
                // Keep the tank visible between the two closely mounted thruster pods.
                Part(0,-.203,1.299,slim ? .171 : .239,.109,.24,undersuit,flare:slim ? .19 : 0);
                Part(0,-.25,1.29,slim ? .156 : .216,.065,.194,shade);
                for (int s=-1; s<=1; s+=2)
                {
                    double x=s*nozzle, pod=slim ? .073 : .112;
                    Part(x,-.239,1.324,pod,.109,.246,slim ? BlackSuit : Rim,slim);
                    Part(x,-.24,1.328,pod+.006,.112,.188,undersuit,slim);
                    Part(x,-.24,1.465,pod+.005,.11,.03,armor);
                    Part(x,-.24,1.16,pod+.003,.104,.032,armor);
                    Part(x,-.343,1.332,.036,.012,.116,Glass);
                    Part(x,-.353,1.334,.016,.009,.077,Beacon);
                    Part(x,-.237,1.552,.066,.078,.05,Joint);
                    Part(x,-.235,1.079,.066,.078,.051,Glass,flare:-.23);
                    Part(x,-.236,1.049,.082,.089,.016,Rim);
                    Part(x,-.237,1.037,.061,.065,.012,Pupil);
                }
                Part(0,-.336,1.322,.08,.076,.193,Ceramic);
                Part(0,-.328,1.516,.041,.046,.037,Rim);
                for (int band=-1; band<=1; band+=2)
                    Part(0,-.335,1.322+.124*band,.083,.082,.019,slim ? Wine : Joint);
                Part(0,-.408,1.322,.04,.016,.114,Glass);
                if (oxygen > 0)
                {
                    double halfHeight=.019*oxygen;
                    Part(0,-.425,1.227+halfHeight,.023,.009,halfHeight,Beacon);
                }
                else if (oxygen == 0)
                    Part(0,-.425,1.24,.025,.01,.018,Crimson);
                // Breathing hose curls over the shoulder to the collar.
                for (int i=0; i<=18; i++)
                {
                    double t=i/18d;
                    Part(.187*Math.Sin(2.18*t),-.323+.40*t,1.518+.026*t+.068*Math.Sin(Math.PI*t),
                        .027,.03,.027,i is 0 or 18 ? Rim : Joint,true);
                }
            }

            void AlienHelmet()
            {
                Part(0,.015,1.496,.185,.196,.065,Joint);
                Part(0,.021,1.522,.207,.215,.041,shade);
                Part(0,.231,1.521,.062,.009,.013,Beacon);
                Part(0,-.083,1.737,.239,.211,.226,shade,true,sweep:-.042);
                Part(0,-.094,1.788,.228,.21,.194,armor,true,sweep:-.049);
                Part(0,-.217,1.819,.09,.107,.124,Rim,true);
                Part(0,-.23,1.82,.059,.105,.102,shade,true);
                Part(0,-.332,1.816,.02,.01,.055,Beacon);
                var face = slim ? Lime : Jade;
                Part(0,.051,1.651,.097,.088,.145,skinShadow,true);
                Part(0,.073,1.735,slim ? .163 : .181,.136,.157,face,true,flare:.24);
                Part(0,.124,1.635,slim ? .084 : .11,.096,.089,face,true,flare:.31);
                Part(0,.203,1.667,.025,.028,.036,face,true);
                Part(0,.218,1.62,slim ? .042 : .061,.005,.006,skinShadow,true);
                Part(0,.156,1.862,.041,.024,.019,ridges,true);
                Part(0,-.009,1.949,.051,.134,.028,Joint,true);
                Part(0,-.011,1.964,.023,.083,.015,Beacon,true);
                for (int s=-1; s<=1; s+=2)
                {
                    Part(s*.092,-.095,1.883,.059,.163,.074,shade,true,sweep:-.059);
                    Part(s*.092,-.114,1.908,.052,.161,.061,armor,true,sweep:-.058);
                    if (slim)
                    {
                        Part(s*.132,-.214,1.932,.046,.17,.051,Rim,true,splay:-s*.047,sweep:.056);
                        Part(s*.132,-.213,1.939,.044,.166,.055,armor,true,splay:-s*.047,sweep:.056);
                        Part(s*.173,-.17,1.826,.038,.15,.042,armor,true,splay:-s*.043,sweep:.054);
                    }
                    else
                    {
                        Part(s*.175,-.167,1.814,.05,.134,.063,Rim,true,splay:s*.026,sweep:.046);
                        Part(s*.177,-.171,1.827,.053,.14,.067,armor,true,splay:s*.029,sweep:.046);
                    }
                    Part(s*.164,.081,1.7,.031,.037,.064,skinShadow,true,splay:s*.046,sweep:-.018);
                    Part(s*.162,.096,1.712,.029,.034,.046,ridges,true,splay:s*.051,sweep:-.021);
                    Part(s*.107,.181,1.762,.031,.028,.037,skinShadow,true,splay:s*.062,sweep:-.025);
                    Part(s*.106,.19,1.766,.023,.023,.031,ridges,true,splay:s*.058,sweep:-.024);
                    Part(s*.114,.162,1.666,.04,.027,.023,ridges,true,splay:s*.036,sweep:-.014);
                    Part(s*.226,-.056,1.717,.032,.074,.077,Joint,true);
                    Part(s*.25,-.056,1.717,.015,.046,.047,Rim,true);
                    Part(s*.26,-.056,1.717,.012,.028,.029,Beacon,true);
                    Eye(s*.085,.187,1.711);
                }
                Eye(0,.202,1.807);
                void Eye(double x, double y, double z)
                {
                    Part(x,y,z,.05,.029,.037,Pupil,true,splay:Math.Sign(x)*.017);
                    Part(x,y+.024,z,.036,.013,.031,Amber,true);
                    Part(x,y+.036,z,.013,.006,.023,Pupil,true);
                    Part(x-.011,y+.041,z+.011,.008,.005,.009,Ceramic,true);
                }
            }

            // Composite the clear front hemisphere against the completed depth buffer.
            // The collar, shell and foreground limbs can all obscure the lens.
            void ClearVisor()
            {
                const double radius = .248, forward = .028;
                double heightAbovePivot = 1.724+bob-.96;
                double cx = 192-160*forward*sn, cy = 192-160*(heightAbovePivot*cp+forward*cs*sp);
                double centerDepth = forward*cs*cp-heightAbovePivot*sp;
                for (int iy=(int)cy-40; iy<=cy+40; iy++)
                for (int ix=(int)cx-40; ix<=cx+40; ix++)
                {
                    if ((uint)ix>=width || (uint)iy>=height) continue;
                    double right=(ix+.5-cx)/(160*radius), up=(cy-iy-.5)/(160*radius);
                    double radius2=right*right+up*up;
                    if (radius2>=1) continue;
                    double front=Math.Sqrt(1-radius2);
                    double faceY=-right*sn+(up*sp-front*cp)*cs;
                    if (faceY<0) continue;
                    int k=iy*width+ix;
                    if (depth[k]>1-(centerDepth-radius*front)*.19) continue;
                    double edge=Math.Pow(1-front,2);
                    double glint=Math.Max(0,1-20*Math.Abs(radius2-.78))*Math.Max(0,up-right*.7-.44);
                    int alpha=(int)Math.Min(238,24+190*edge+270*glint);
                    uint tint=glint>.12 ? 0xf4ffffu : 0x70cdebu;
                    if (faceY<.105) { alpha=255; tint=faceY<.037 ? 0x293947u : 0xc1d5dbu; }
                    uint rgb=(uint)pixels[k], src=(uint)alpha,dst=255-src;
                    uint mix=((rgb&0xff00ff)*dst+(tint&0xff00ff)*src)>>8&0xff00ff;
                    mix|=((rgb&0xff00)*dst+(tint&0xff00)*src)>>8&0xff00;
                    pixels[k]=(int)((src+((rgb>>24)*dst+127)/255)<<24|mix);
                }
            }

            void Part(double x, double y, double z, double rx, double ry, double rz, int[] material,
                bool round = false, double sweep = 0, double splay = 0, double flare = 0)
            {
                // Small fittings need fewer triangles than the large curved shells.
                var circle = Math.Max(rx,ry) > .087 ? ShellRing : TrimRing;
                int count = circle.Length;
                Span<Vertex> ring = stackalloc Vertex[count];
                Span<Vertex> prev = stackalloc Vertex[count];
                var sections = round ? (count == ShellRing.Length ? Curved : RoundedTrim) : Beveled;
                bool luminous = material == Beacon || material == Amber;
                for (int j=0; j<sections.Length; j++)
                {
                    var (h, radius, radial, vertical) = sections[j];
                    double r = radius * (1 + flare*h);
                    for (int i=0; i<count; i++)
                    {
                        var (nx,ny) = circle[i];
                        double px=x+splay*h+rx*r*nx, dy=y+sweep*h+ry*r*ny, dz=z+rz*h-pivot;
                        double py=offsetY+dy*cos-dz*sin, pz=pivot+offsetZ+dy*sin+dz*cos+bob-.96;
                        double f = px*sn+py*cs;
                        // Inverse-transpose the normal for elongated and swept parts.
                        double lx=nx*radial/rx, ly=ny*radial/ry;
                        double lz=(vertical-lx*splay-ly*sweep-radial*radius*flare)/rz;
                        double len = Math.Sqrt(lx*lx+ly*ly+lz*lz);
                        (ly,lz) = (ly*cos-lz*sin,ly*sin+lz*cos);
                        double left = (ly*sn-lx*cs)/len;
                        double face = (lz*sp-(lx*sn+ly*cs)*cp)/len;
                        double up = (lz*cp+(lx*sn+ly*cs)*sp)/len;
                        double light = .40*left + .62*up + .60*face;
                        double rim = 1 - Math.Abs(face);
                        double shine = Math.Clamp(.29*left+.37*up+.882*face,0,1);
                        shine *= shine; shine *= shine; shine *= shine;
                        float l = luminous ? 235 : (float)Math.Clamp(105+103*light+45*rim*rim+49*shine*shine,52,255);
                        float inv = (float)(1-(f*cp-pz*sp)*.19);
                        ring[i] = new((float)(192+160*(px*cs-py*sn)),(float)(192-160*(pz*cp+f*sp)),inv,l*inv);
                    }
                    if (j > 0)
                        for (int i=0; i<count; i++)
                        {
                            int k=(i+1)%count;
                            Front(prev[i],prev[k],ring[i]);
                            Front(prev[k],ring[k],ring[i]);
                        }
                    ring.CopyTo(prev);
                }

                void Front(Vertex a, Vertex b, Vertex c)
                {
                    if ((b.X-a.X)*(c.Y-a.Y) < (c.X-a.X)*(b.Y-a.Y))
                        Triangle(a,b,c,material);
                }
            }
        }

        // Preserve the full resolution at close range. For the smaller radar
        // marker, average four samples before storing a compact pose.
        private BitmapSource FinishEngineer(bool closeUp)
        {
            if (closeUp)
            {
                for (int i=0; i<pixels.Length; i++) pixels[i]=(int)Shade(i);
                return BitmapSource.Create(width,height,96,96,PixelFormats.Pbgra32,null,pixels,width*4);
            }
            var output = new int[192*192];
            for (int y=0; y<192; y++)
            for (int x=0; x<192; x++)
            {
                int i=2*y*width+2*x;
                uint a=Shade(i), b=Shade(i+1), c=Shade(i+width), d=Shade(i+width+1);
                uint rb=((a&0xff00ff)+(b&0xff00ff)+(c&0xff00ff)+(d&0xff00ff)+0x020002)>>2;
                uint ag=(((a>>8)&0xff00ff)+((b>>8)&0xff00ff)+((c>>8)&0xff00ff)+((d>>8)&0xff00ff)+0x020002)>>2;
                output[y*192+x]=(int)((rb&0xff00ff)|((ag&0xff00ff)<<8));
            }
            return BitmapSource.Create(192,192,96,96,PixelFormats.Pbgra32,null,output,192*4);

            uint Shade(int i)
            {
                float z=depth[i];
                uint rgb=(uint)pixels[i];
                if (z==0 || rgb>>24!=255) return rgb;
                // Small contact shadows where one plate overlaps another.
                if (i<width*5 || i>=depth.Length-width*5) return rgb;
                int occlusion = (depth[i-5]>z+.008f?1:0)+(depth[i+5]>z+.008f?1:0)
                    +(depth[i-5*width]>z+.008f?2:0)+(depth[i+5*width]>z+.008f?1:0);
                if (occlusion==0) return rgb;
                uint scale=(uint)(256-occlusion*21);
                return 0xff000000u|((rgb&0xff00ff)*scale>>8&0xff00ff)|((rgb&0xff00)*scale>>8&0xff00);
            }
        }

        private static (double X,double Y)[] Meridian(int n) => Enumerable.Range(0,n)
            .Select(i => (Math.Cos(Math.Tau*i/n),Math.Sin(Math.Tau*i/n))).ToArray();
        private static readonly (double,double)[] ShellRing = Meridian(20), TrimRing = Meridian(10);
        private static (double,double,double,double)[] Arc(int divisions) => Enumerable.Range(0,divisions+1)
            .Select(i => { var (h,r) = Math.SinCos(Math.PI*(i/(double)divisions-.5)); return (h,r,r,h); }).ToArray();
        // Height, radius and the radial and vertical components of the surface normal.
        private static readonly (double,double,double,double)[] Curved = Arc(12), RoundedTrim = Arc(7),
            Beveled = [(-1,0,0,-1),(-.97,.64,.19,-.98),(-.83,.9,.71,-.71),(-.54,.986,.97,-.2),
                (0,1,1,0),(.54,.986,.97,.2),(.83,.9,.71,.71),(.97,.64,.19,.98),(1,0,0,1)];
    }
}
