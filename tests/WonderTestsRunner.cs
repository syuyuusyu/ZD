using Godot;
using System;

public partial class WonderTestsRunner : Node
{
    public override void _Ready()
    {
        try
        {
            WonderTests.RunAll();
            GD.Print("ZD_WONDER_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_WONDER_FAILED: ", error);
            GetTree().Quit(1);
        }
    }
}
