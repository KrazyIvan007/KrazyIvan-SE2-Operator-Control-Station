namespace VkbHosasControl;

internal static class VirpilViews
{
    private static Point B(string label,int x,int y) => new(label,label,x/400d,y/400d);
    private static Point A(string label,int x,int y) => new(label,label,x/400d,y/400d,"Axis");
    private static Point H(string label,int x,int y,HatLayout layout) => new(label,label,x/400d,y/400d,Hat:layout);

    public static readonly View[] All =
    [
        new("PrimeL","Grip","PrimeL09",[
            H("Upper four-way hat",167,57,HatLayout.FourWayClick),B("Upper face button",203,62),
            H("Analog ministick",278,95,HatLayout.AnalogClick),H("Middle four-way hat",236,109,HatLayout.FourWayClick),
            B("Lower face button",184,115),B("Encoder up",75,127),B("Encoder down",73,147),B("Encoder push · first stage",65,138),
            H("Lower two-way hat",216,150,HatLayout.TwoWayClick),B("Encoder push · second stage",81,140)
        ]),
        new("PrimeR","Grip","PrimeR09",[
            H("Upper four-way hat",225,53,HatLayout.FourWayClick),B("Upper face button",194,57),
            H("Analog ministick",123,91,HatLayout.AnalogClick),H("Middle four-way hat",165,108,HatLayout.FourWayClick),
            B("Lower face button",218,117),B("Encoder up",322,128),B("Encoder down",324,148),B("Encoder push · first stage",331,138),
            H("Lower two-way hat",183,154,HatLayout.TwoWayClick),B("Encoder push · second stage",318,139)
        ]),
        new("PrimeL","Trigger side","PrimeL01",[
            B("Flip trigger up",131,160),B("Flip trigger press",144,174),B("Flip trigger combined stage",148,188),
            B("Main trigger · first stage",171,189),B("Main trigger · second stage",172,197),
            A("Brake lever axis",151,233),B("Brake lever button",156,259),A("Grip twist",213,344)
        ]),
        new("PrimeR","Trigger side","PrimeR01",[
            B("Flip trigger up",123,165),B("Flip trigger press",140,175),B("Flip trigger combined stage",148,190),
            B("Main trigger · first stage",170,182),B("Main trigger · second stage",168,191),
            A("Brake lever axis",154,231),B("Brake lever button",163,260),A("Grip twist",214,344)
        ]),
        new("PrimeL","Opposite side","PrimeL05",[
            H("Rear four-way hat",157,183,HatLayout.FourWayClick),B("Rear button",175,266)
        ]),
        new("PrimeR","Opposite side","PrimeR03",[
            H("Rear four-way hat",243,187,HatLayout.FourWayClick),B("Rear button",229,268)
        ]),
        ..new[]{"PrimeL","PrimeR"}.Select(key => new View(key,"Base","WarbrdBase",[
            A("Stick X",187,111),A("Stick Y",207,125)
        ]))
    ];
}
