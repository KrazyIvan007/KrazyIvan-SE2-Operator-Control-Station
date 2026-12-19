using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SE2VkbHosas;

namespace VkbHosasControl;

internal sealed class DeadZoneEditor : StackPanel
{
    private const double Size=128;
    private const double Center=Size/2;
    private readonly Slider[] sliders=new Slider[4];
    private readonly TextBox[] numbers=new TextBox[4];
    private readonly CheckBox horizontal=new(),vertical=new();
    private readonly Canvas crosshair=new() { Width=Size,Height=Size,ClipToBounds=true };
    private readonly Rectangle zone=new();
    private readonly Ellipse poseMarker=new() { Width=8,Height=8,Visibility=Visibility.Collapsed };
    private readonly Brush foreground=(Brush)Application.Current.FindResource("Text");
    private readonly Brush accent=(Brush)Application.Current.FindResource("Accent");
    private bool updating;
    private int lastHorizontal=0,lastVertical=2;
    private (double Yaw,double Pitch)? origin;

    public HeadDeadZone Value => new(sliders[0].Value,sliders[1].Value,sliders[2].Value,sliders[3].Value,
        horizontal.IsChecked==true,vertical.IsChecked==true);

    public DeadZoneEditor(HeadDeadZone settings)
    {
        Margin=new Thickness(0,10,0,8);
        Children.Add(new TextBlock { Text="Centered dead zone",FontSize=17,FontWeight=FontWeights.SemiBold });
        Children.Add(new TextBlock { Text="Set the head angle in degrees that stays centered in each direction.",
            TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,3,0,7) });

        var grid=new Grid { HorizontalAlignment=HorizontalAlignment.Center };
        for(var i=0;i<3;i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
            grid.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
        }
        AddDirection(0,"Left",settings.Left,1,0);
        AddDirection(1,"Right",settings.Right,1,2);
        AddDirection(2,"Up",settings.Up,0,1);
        AddDirection(3,"Down",settings.Down,2,1);
        var plate=new Border { BorderBrush=(Brush)Application.Current.FindResource("Line"),BorderThickness=new Thickness(1),
            Background=(Brush)Application.Current.FindResource("Panel"),Child=crosshair, Margin=new Thickness(12,4,12,4) };
        Grid.SetColumn(plate,1); Grid.SetRow(plate,1); grid.Children.Add(plate);
        zone.Fill=new SolidColorBrush(Color.FromArgb(66,114,214,239));
        zone.Stroke=accent;
        zone.StrokeThickness=1;
        crosshair.Children.Add(zone);
        crosshair.Children.Add(new Line {X1=0,Y1=Center,X2=Size,Y2=Center,Stroke=accent,Opacity=.6});
        crosshair.Children.Add(new Line {X1=Center,Y1=0,X2=Center,Y2=Size,Stroke=accent,Opacity=.6});
        poseMarker.Fill=Brushes.White;
        crosshair.Children.Add(poseMarker);
        Children.Add(grid);

        var locks=new WrapPanel { HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,8,0,0) };
        InitLock(horizontal,"Lock left / right",settings.LockHorizontal,0);
        InitLock(vertical,"Lock up / down",settings.LockVertical,2);
        Children.Add(locks);
        RefreshZone();

        void AddDirection(int index,string label,double current,int row,int col)
        {
            var panel=new StackPanel { Width=130,VerticalAlignment=VerticalAlignment.Center };
            panel.Children.Add(new TextBlock { Text=label+" (°)",FontWeight=FontWeights.SemiBold });
            var inline=new DockPanel { Margin=new Thickness(0,3,0,0) };
            var number=new TextBox { Width=39,Padding=new Thickness(3,1,2,1),VerticalContentAlignment=VerticalAlignment.Center };
            var initial=double.IsFinite(current)?Math.Clamp(current,0,HeadDeadZone.MaxDegrees):0;
            var slider=new Slider { Minimum=0,Maximum=HeadDeadZone.MaxDegrees,Value=initial,SmallChange=.5,LargeChange=5,
                IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,4,0) };
            sliders[index]=slider;
            numbers[index]=number;
            number.Text=initial.ToString("0.##",CultureInfo.CurrentCulture);
            DockPanel.SetDock(number,Dock.Right);
            inline.Children.Add(number);
            inline.Children.Add(slider);
            panel.Children.Add(inline);
            Grid.SetRow(panel,row); Grid.SetColumn(panel,col); grid.Children.Add(panel);
            slider.ValueChanged+=(_,_)=> { if(!updating) Update(index,slider.Value); };
            number.KeyDown+=(_,e)=> {
                if(e.Key==Key.Enter) { Commit(index); e.Handled=true; }
            };
            number.LostKeyboardFocus+=(_,_)=>Commit(index);
        }

        void InitLock(CheckBox box,string label,bool value,int pair)
        {
            box.Content=label;
            box.Foreground=foreground;
            box.Margin=new Thickness(5,0,10,0);
            box.IsChecked=value;
            box.Checked+=(_,_)=> {
                var last=pair==0?lastHorizontal:lastVertical;
                Update(last,sliders[last].Value);
            };
            locks.Children.Add(box);
        }
    }

    public void Commit()
    {
        for(var i=0;i<numbers.Length;i++) Commit(i);
    }

    private void Commit(int index)
    {
        var text=numbers[index].Text;
        if ((double.TryParse(text,NumberStyles.Float,CultureInfo.CurrentCulture,out var value)
            || double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out value))
            && double.IsFinite(value))
        {
            if(Math.Abs(sliders[index].Value-value)>.001) Update(index,value);
        }
        numbers[index].Text=sliders[index].Value.ToString("0.##",CultureInfo.CurrentCulture);
    }

    private void Update(int index,double requested)
    {
        var value=Math.Round(Math.Clamp(requested,0,HeadDeadZone.MaxDegrees),2);
        updating=true;
        Write(index);
        if (index<2)
        {
            lastHorizontal=index;
            if(horizontal.IsChecked==true) Write(index^1);
        }
        else
        {
            lastVertical=index;
            if(vertical.IsChecked==true) Write(index^1);
        }
        updating=false;
        RefreshZone();

        void Write(int i)
        {
            sliders[i].Value=value;
            numbers[i].Text=value.ToString("0.##",CultureInfo.CurrentCulture);
        }
    }

    private void RefreshZone()
    {
        var value=Value;
        var scale=(Center-2)/HeadDeadZone.MaxDegrees;
        Canvas.SetLeft(zone,Center-value.Left*scale);
        Canvas.SetTop(zone,Center-value.Up*scale);
        zone.Width=(value.Left+value.Right)*scale;
        zone.Height=(value.Up+value.Down)*scale;
    }

    public void ShowPose(double yaw,double pitch)
    {
        origin??=(yaw,pitch);
        var x=Math.IEEERemainder(yaw-origin.Value.Yaw,360);
        var y=Math.IEEERemainder(pitch-origin.Value.Pitch,360);
        var scale=(Center-4)/HeadDeadZone.MaxDegrees;
        Canvas.SetLeft(poseMarker,Center+Math.Clamp(x,-45,45)*scale-4);
        Canvas.SetTop(poseMarker,Center-Math.Clamp(y,-45,45)*scale-4);
        poseMarker.Visibility=Visibility.Visible;
    }

    internal void VerifyLocks()
    {
        horizontal.IsChecked=true;
        vertical.IsChecked=true;
        numbers[0].Text="7";
        Commit(0);
        numbers[3].Text="11";
        Commit(3);
        if (Value.Left!=7 || Value.Right!=7 || Value.Down!=11 || Value.Up!=11)
            throw new InvalidOperationException("A locked dead-zone pair did not update from typed input.");
    }

    public void ClearPose()
    {
        origin=null;
        poseMarker.Visibility=Visibility.Collapsed;
    }
}

