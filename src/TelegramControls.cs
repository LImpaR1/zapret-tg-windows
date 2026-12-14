using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ZapretDesktop {
internal sealed class TelegramEntryPanel:Panel {
    internal Color FieldColor=Color.FromArgb(30,30,30),LineColor=Color.FromArgb(58,58,58);
    internal TelegramEntryPanel(){DoubleBuffered=true;Padding=new Padding(10,7,10,7);SetStyle(ControlStyles.ResizeRedraw,true);}
    protected override void OnPaintBackground(PaintEventArgs e){
        e.Graphics.Clear(Parent==null?BackColor:Parent.BackColor);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using(var path=UiShapes.RoundedRectangle(new Rectangle(0,0,Width-1,Height-1),10))
        using(var fill=new SolidBrush(FieldColor))using(var pen=new Pen(LineColor,1)) {e.Graphics.FillPath(fill,path);e.Graphics.DrawPath(pen,path);}
    }
}
internal sealed class TelegramCheckBox:CheckBox {
    internal Color FieldColor=Color.FromArgb(30,30,30),LineColor=Color.FromArgb(58,58,58),Accent=Color.FromArgb(51,144,236);
    internal TelegramCheckBox(){AutoSize=false;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);}
    protected override void OnPaint(PaintEventArgs e){
        e.Graphics.Clear(Parent.BackColor);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;int y=(Height-20)/2;
        using(var path=UiShapes.RoundedRectangle(new Rectangle(1,y+1,19,19),6))
        using(var fill=new SolidBrush(Checked?Accent:FieldColor))using(var border=new Pen(Checked?Accent:LineColor,2)){e.Graphics.FillPath(fill,path);e.Graphics.DrawPath(border,path);}
        if(Checked)using(var pen=new Pen(Color.White,2)){pen.StartCap=pen.EndCap=LineCap.Round;e.Graphics.DrawLines(pen,new[]{new Point(5,y+10),new Point(9,y+14),new Point(16,y+6)});}
        TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(30,0,Width-30,Height),Enabled?ForeColor:Color.FromArgb(142,142,142),TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
    }
}
}
