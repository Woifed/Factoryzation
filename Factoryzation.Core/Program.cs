using System;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core;

public static class Program
{
    public static void Main(string[] args)
    {
        Console.WriteLine("=== Factoryzation ===");
        Console.WriteLine("Minecraft + Factorio hybrid game");
        Console.WriteLine("Controls:");
        Console.WriteLine("  WASD - Move");
        Console.WriteLine("  Space - Jump");
        Console.WriteLine("  Shift - Sprint");
        Console.WriteLine("  Ctrl - Crouch");
        Console.WriteLine("  F - Toggle fly");
        Console.WriteLine("  Alt - Dash (parkour armor)");
        Console.WriteLine("  Left Mouse - Break block");
        Console.WriteLine("  Right Mouse - Place block");
        Console.WriteLine("  F1 - Toggle mouse capture");
        Console.WriteLine("  F11 - Toggle fullscreen");
        Console.WriteLine("  Esc - Quit");
        Console.WriteLine("=====================");

        var game = new Game();
        game.Run();
    }
}
