using System;

// Turns measured screens into projections. The eye is centred in front of the
// middle screen, and each side screen turns towards it around the shared edge.
sealed class ScreenSetup {
    public readonly double Center,Side,Yaw,Shift,Total;
    public readonly bool Valid;
    const double Degrees=180/Math.PI;
    public ScreenSetup(double inches,double distance,double angle,double gapMillimetres){
        double diagonal=inches*2.54,w=diagonal*16/Math.Sqrt(337),h=diagonal*9/Math.Sqrt(337);
        double gap=gapMillimetres/20; // half of it on each side of the hinge, in cm
        double a=angle/Degrees,hinge=w/2+gap;
        // Distance from the eye to the plane of a side screen, and from the
        // foot of that perpendicular to the middle of its image.
        double normal=hinge*Math.Sin(a)+distance*Math.Cos(a);
        double middle=hinge*Math.Cos(a)-distance*Math.Sin(a)+gap+w/2;
        Yaw=angle;
        if(normal<=0)return;
        Center=2*Math.Atan(h/2/distance)*Degrees;
        Side=2*Math.Atan(h/2/normal)*Degrees;
        Shift=middle/(w/2);
        Total=2*(angle+Math.Atan((middle+w/2)/normal)*Degrees);
        // The same limits as camera_settings.h.
        Valid=Center>=5 && Center<=150 && Side>=5 && Side<=150 && Math.Abs(Shift)<=4;
    }
}
