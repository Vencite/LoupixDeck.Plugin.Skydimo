using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LoupixDeck.Plugin.Skydimo.Skydimo;

/// <summary>Finds the ports skydimo-core listens on. Skydimo only prints its port to the process that starts it.</summary>
internal static class CorePort
{
    private const int AfInet = 2, TcpTableOwnerPidListener = 3, RowSize = 24;

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(byte[]? table, ref int size, bool order, int family, int tableClass, uint reserved);

    public static IReadOnlyList<int> Find()
    {
        var pids = new HashSet<uint>();
        foreach (var process in Process.GetProcessesByName("skydimo-core"))
            using (process) pids.Add((uint)process.Id);
        if (pids.Count == 0) return [];

        int size = 0;
        GetExtendedTcpTable(null, ref size, false, AfInet, TcpTableOwnerPidListener, 0);
        // The table may grow between the two calls.
        size += RowSize * 16;
        var table = new byte[size];
        return GetExtendedTcpTable(table, ref size, false, AfInet, TcpTableOwnerPidListener, 0) == 0 ? Parse(table, pids) : [];
    }

    /// <summary>MIB_TCPTABLE_OWNER_PID: a count, then rows of state, local address, local port, remote address, remote port, pid.</summary>
    internal static IReadOnlyList<int> Parse(ReadOnlySpan<byte> table, IReadOnlySet<uint> pids)
    {
        var ports = new List<int>();
        int count = BinaryPrimitives.ReadInt32LittleEndian(table);
        for (int i = 0; i < count; i++)
        {
            var row = table.Slice(4 + i * RowSize, RowSize);
            if (pids.Contains(BinaryPrimitives.ReadUInt32LittleEndian(row[20..])))
                ports.Add(BinaryPrimitives.ReadUInt16BigEndian(row[8..]));
        }
        return ports;
    }
}
