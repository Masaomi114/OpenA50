using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using OpenA50.Core;

namespace OpenA50.Tests;

/// <summary>
/// 模拟的基站：按收到的命令改自己的状态、按真机格式回应。只实现 OpenA50 用到的命令。
/// 写命令故意轮流用“状态 00”和“状态 02 + 回显”两种回应，两种都要能认。
/// </summary>
internal sealed class FakeBase : IHidTransport
{
    public int Active = 1;
    public bool On = true, Docked = false;
    public int Battery = 80;
    public readonly string[] Names = ["ASTRO", "PRO", "STUDIO"];
    public readonly int[][] Gains = [[6, -5, 0, 7, 7], [5, -2, 1, 7, 1], [0, 0, 0, 5, 7]];
    public readonly int[][] Hz = [[90, 406, 783, 4001, 7001], [95, 406, 783, 3901, 6339], [95, 419, 783, 3499, 6100]];
    public readonly int[][] Bw = [[0, 8192, 8192, 8192, 0], [0, 8192, 8192, 2048, 0], [0, 4096, 8192, 4096, 0]];
    public readonly Dictionary<int, int> Sliders = new() { [4] = 100, [5] = 0 };
    public int Gate, DefaultBalance = 128, Alert = 50;
    public int Saves;
    public readonly List<byte> Commands = [];

    private readonly BlockingCollection<byte[]> _out = new();
    private int _ackToggle;

    public void Flush() { while (_out.TryTake(out _)) { } }

    public Task WriteAsync(byte[] r, CancellationToken ct)
    {
        byte cmd = r[1];
        var p = r.AsSpan(3, r[2]).ToArray();
        lock (this)
        {
            Commands.Add(cmd);
            _out.Add(Handle(cmd, p));
        }
        return Task.CompletedTask;
    }

    public Task<byte[]> ReadAsync(CancellationToken ct) => Task.Run(() => _out.Take(ct), ct);

    public void Dispose() { }

    private byte[] Handle(byte cmd, byte[] p)
    {
        switch (cmd)
        {
            case 0x54: return Ok((byte)((On ? 2 : 0) | (Docked ? 1 : 0)));
            case 0x7C: return Ok((byte)Battery);
            case 0x6C: return Ok((byte)Active);
            case 0x67: Active = p[0]; return Ack(cmd, p[0]);
            case 0x6E:
            {
                var n = Encoding.UTF8.GetBytes(Names[p[0] - 1]);
                return Ok([0x6E, p[0], .. n, 0]);
            }
            case 0x6D:
                Names[p[0] - 1] = Encoding.UTF8.GetString(p, 2, p[1] - 1);
                return Ack(cmd, p[0]);
            case 0x69:
            {
                var g = Gains[p[0] - 1].Select(x => (byte)(x + 12)).ToArray();
                return Ok([0x69, p[0], .. g, .. g]);
            }
            case 0x63:
                Gains[p[0] - 1] = [.. p[1..6].Select(x => x - 12)];
                return Ack(cmd, p[0]);
            case 0x70:
            {
                int pr = p[0] - 1, b = p[1] - 1;
                var d = new byte[11];
                d[0] = 0x70; d[1] = p[0]; d[2] = p[1];
                BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(3), (ushort)Bw[pr][b]);
                BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(5), (ushort)Bw[pr][b]);
                BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(7), (ushort)Hz[pr][b]);
                BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(9), (ushort)Hz[pr][b]);
                return Ok(d);
            }
            case 0x6F:
            {
                int pr = p[0] - 1, b = p[1] - 1;
                Bw[pr][b] = BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(2));
                Hz[pr][b] = BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(4));
                return Ack(cmd, p[0]);
            }
            case 0x68: return Ok(0x68, p[0], (byte)Sliders[p[0]]);
            case 0x62: Sliders[p[0]] = p[1]; return Ack(cmd, p[0]);
            case 0x6A: return Ok(0x6A, (byte)Gate);
            case 0x64: Gate = p[0]; return Ok(p[0]);
            case 0x77: return Ok((byte)DefaultBalance);
            case 0x73: DefaultBalance = p[0]; return Ack(cmd);
            case 0x7A: return Ok((byte)Alert);
            case 0x76: Alert = p[0]; return Ack(cmd);
            case 0x61: Saves++; return Ack(cmd);
            case 0x03: return Ok(new byte[25]);
            case 0x55: case 0xD6: return Ok(43);
            case 0xDA: return Ok(0, 0, 0, 0);
            default: throw new InvalidOperationException($"模拟基站没实现命令 0x{cmd:X2}");
        }
    }

    private static byte[] Frame(byte status, byte[] data)
    {
        var r = new byte[64];
        r[0] = 2; r[1] = status; r[2] = (byte)data.Length;
        data.CopyTo(r, 3);
        return r;
    }

    private static byte[] Ok(params byte[] data) => Frame(A50Protocol.StatusOk, data);

    private byte[] Ack(byte cmd, params byte[] index)
        => ++_ackToggle % 2 == 0 ? Frame(A50Protocol.StatusAccepted, []) : Ok([cmd, .. index, 0]);
}
