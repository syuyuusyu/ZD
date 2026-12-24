using Godot;
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

// Test-only TCP exchange. Each side runs in its own headless Godot process.
public partial class Loopback : Node
{
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            if (args[0] == "server")
            {
                using var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                GD.Print($"ZD_LISTEN {((IPEndPoint)listener.LocalEndpoint).Port}");
                using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
                Exchange(peer, true);
            }
            else
            {
                using var peer = new TcpClient();
                await peer.ConnectAsync(IPAddress.Loopback, int.Parse(args[1]), timeout.Token);
                Exchange(peer, false);
            }
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_LOOPBACK_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void Exchange(TcpClient peer, bool host)
    {
        peer.ReceiveTimeout = peer.SendTimeout = 5000;
        using var stream = peer.GetStream();
        using var input = new BinaryReader(stream);
        using var output = new BinaryWriter(stream);
        if (host)
        {
            // Bind this connection to player 2. A packet cannot choose its own player.
            const int remote = 2;
            var world = new UnitWorld(new TestMap());
            var localUnit = world.Spawn(1, new Vector2(61, 61));
            var remoteUnit = world.Spawn(remote, new Vector2(63, 63));
            output.Write(localUnit.Id);
            output.Write(remoteUnit.Id);
            world.CommandResolved += (_, accepted) => output.Write(accepted);
            for (int i = 0; i < 3; i++)
            {
                int sequence = input.ReadInt32();
                int unit = input.ReadInt32();
                var target = new Vector2(input.ReadSingle(), input.ReadSingle());
                world.Enqueue(new MoveCommand(remote, sequence, [unit], target));
                world.Step();
            }
            for (int i = 0; i < 60; i++) world.Step();
            if (localUnit.Position != new Vector2(61, 61))
                throw new Exception("Remote command moved the host unit");
            output.Write(remoteUnit.Position.X);
            output.Write(remoteUnit.Position.Y);
            return;
        }

        int hostId = input.ReadInt32();
        int ownId = input.ReadInt32();
        var goal = new Vector2(68, 68);
        bool Move(int sequence, int id)
        {
            output.Write(sequence);
            output.Write(id);
            output.Write(goal.X);
            output.Write(goal.Y);
            return input.ReadBoolean();
        }

        if (!Move(1, ownId)) throw new Exception("Valid order rejected");
        if (Move(1, ownId)) throw new Exception("Duplicate order executed");
        if (Move(2, hostId)) throw new Exception("Unauthorized order executed");
        if (new Vector2(input.ReadSingle(), input.ReadSingle()) != goal)
            throw new Exception("Remote unit did not arrive");
        GD.Print("ZD_LOOPBACK_OK");
    }
}
