using RomSymbolFinder;
using System.Linq;

if (args.Length < 4)
{
    Console.WriteLine("Usage: RomSymbolFinder <symbols.sym> <original_rom.gba> <modified_rom.gba> <symbol_name/address> [<symbol_name/address> ...]");
    return;
}

var symbols = new List<GBASymbol>();
using (var stream = File.Open(args[0], FileMode.Open, FileAccess.Read))
{
    using var reader = new StreamReader(stream);
    string? line;
    while ((line = reader.ReadLine()) != null)
    {
        if (string.IsNullOrWhiteSpace(line))
            continue;
        try
        {
            symbols.Add(new GBASymbol(Symbol.FromString(line)));
        }
        catch (ArgumentException ex)
        {
            Console.WriteLine($"Error parsing line: {line}. {ex.Message}");
        }
    }
};

symbols.Sort((a, b) => a.Address.CompareTo(b.Address));

var symbolNames = args.Skip(3).ToList();
var symbolsToFind = symbolNames.Select(name =>
{
    if (UInt32.TryParse(name, System.Globalization.NumberStyles.HexNumber, null, out UInt32 address))
    {
        if (address < 0x02000000)
            address += 0x08000000; // Adjust for GBA memory mapping (assume ROM address)

        var symbol = symbols.Find(s => s.Address == address);
        if (symbol != null)
            return (name, symbol);

        symbol = symbols.Find(s => s.Address < address && address < s.Address + s.Size);
        if (symbol != null)
        {
            Console.WriteLine($"Warning: Address {address:X8} is within the range of symbol {symbol.Name} at {symbol.Address:X8} (0x{(address - symbol.Address):X} bytes in).");
            return (name, symbol);
        }
        else
            Console.WriteLine($"Warning: No symbol found for address {address:X8}.");
    }
    else
    {
        var symbol = symbols.Find(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (symbol != null)
            return (name, symbol);
    }
    return (name, symbol: null);
}).ToList();

var symbolMatches = symbolsToFind.Where(stf=>stf.symbol != null).Select(sym =>
{
    var symbol = sym.symbol;
    var foundPointers = new List<UInt32>();
    var symbolAddressBytesLE = BitConverter.GetBytes(symbol.ThumbAddress);
    if (!BitConverter.IsLittleEndian)
        Array.Reverse(symbolAddressBytesLE);
    Console.WriteLine($"Searching for symbol: {symbol.Name} at address {symbol.Address:X8} ({BitConverter.ToString(symbolAddressBytesLE).Replace("-", " ")})");
    return (symbol, symbolAddressBytesLE, foundPointers);
}).ToList();

using (var stream = File.Open(args[1], FileMode.Open, FileAccess.Read))
{
    if (stream.Length < 4)
    {
        Console.WriteLine($"File {args[1]} is too small to contain any pointers.");
        return;
    }

    for (UInt32 i = 0; i < stream.Length - 4; i++)
    {
        stream.Seek(i, SeekOrigin.Begin);
        var buffer = new byte[4];
        stream.Read(buffer, 0, buffer.Length);
        foreach (var (symbol, symbolAddressBytesLE, foundPointers) in symbolMatches)
        {
            if (buffer.SequenceEqual(symbolAddressBytesLE))
            {
                foundPointers.Add(i + 0x08000000);
                i += (uint)symbolAddressBytesLE.Length - 1; // Skip past this match
            }
        }
    }
}

foreach (var (symbol, _, foundPointers) in symbolMatches)
{
    if (foundPointers.Count > 0)
    {
        Console.WriteLine($"{symbol}: {foundPointers.Count} pointers found in original ROM at\n\t{string.Join("\n\t", foundPointers.Select(pointer =>
        {
            var inSymbol = symbols.Find(s => s.Address <= pointer && pointer < s.Address + s.Size);
            return (pointer, inSymbol);
        }).Select(p => $"{p.pointer:X8} (in {(p.inSymbol?.ToString() ?? "No matching symbol")})"))}");
    }
    else
    {
        Console.WriteLine($"{symbol}: No pointers found in original ROM.");
    }
}

var symbolSummary = new Dictionary<GBASymbol, (List<UInt32> foundPointers, List<UInt32> newPointers)>();

using (var stream = File.Open(args[2], FileMode.Open, FileAccess.Read))
{
    if (stream.Length < 4)
    {
        Console.WriteLine($"File {args[2]} is too small to contain any pointers.");
        return;
    }
    foreach (var (symbol, _, foundPointers) in symbolMatches)
    {
        var movedDeleted = new List<GBASymbol>();
        var unchanged = new List<GBASymbol>();
        var newAddress = new List<(uint newAddr, GBASymbol symbol)>();
        foreach (var pointer in foundPointers)
        {
            var inSymbol = symbols.Find(s => s.Address <= pointer && pointer < s.Address + s.Size);
            if (inSymbol == null)
                continue;
            stream.Seek(pointer - 0x08000000, SeekOrigin.Begin);
            var buffer = new byte[4];
            stream.Read(buffer, 0, buffer.Length);
            if (!BitConverter.IsLittleEndian)
                Array.Reverse(buffer); // Ensure we read the address in little-endian format
            uint foundAddress = BitConverter.ToUInt32(buffer, 0);
            if (GBASymbol.GetMemoryDomain(foundAddress) != symbol.Domain)
                movedDeleted.Add(inSymbol);
            else if (foundAddress == symbol.Address)
                unchanged.Add(inSymbol);
            else
                newAddress.Add((foundAddress, inSymbol));
        }

        if (movedDeleted.Count > 0)
        {
            Console.WriteLine($"{symbol}: {movedDeleted.Count} symbols seem to have been moved or deleted in modified ROM.");
            foreach (var sym in movedDeleted)
            {
                Console.WriteLine($"\tMoved/Deleted: {sym}");
            }
        }
        if (unchanged.Count > 0)
        {
            Console.WriteLine($"{symbol}: {unchanged.Count} symbols seem unchanged in modified ROM.");
            foreach (var sym in unchanged)
            {
                Console.WriteLine($"\tUnchanged: {sym}");
            }
        }
        if (newAddress.Count > 0)
        {
            Console.WriteLine($"{symbol}: {newAddress.Count} modified pointers found in modified ROM.");
            foreach (var (newAddr, sym) in newAddress)
            {
                Console.WriteLine($"\tNew Address: {newAddr:X8} in {sym}");
            }
        }
        var allFoundAddresses = newAddress.Select(a => a.newAddr).Concat(unchanged.Select(_ => symbol.Address)).ToList();
        allFoundAddresses.Sort((a, b) => allFoundAddresses.Count(c => c == b) - allFoundAddresses.Count(c => c == a)); // Sort by frequency

        symbolSummary[symbol] = (foundPointers, newPointers: allFoundAddresses.Count > 0 ? allFoundAddresses.Distinct().ToList() : []);
    }
}

// Summary of the results
Console.WriteLine("\nSummary of results:");
foreach (var sym in symbolsToFind)
{
    var symbol = sym.symbol;
    var originalPointers = (symbol != null && symbolSummary.ContainsKey(symbol)) ? symbolSummary[symbol].foundPointers : [];
    var pointers = (symbol != null && symbolSummary.ContainsKey(symbol)) ? symbolSummary[symbol].newPointers : [];
    if (symbol == null)
        Console.WriteLine($"Address or Symbol '{sym.name}' could not be found in the symbol file.");
    else if (originalPointers.Count < 1)
        Console.WriteLine($"{symbol} has no pointers in the original game to go off of.");
    else if (pointers.Count == 1 && pointers[0] == symbol.Address)
        Console.WriteLine($"{symbol} seems to be unmoved in the modified game. (Still at {pointers[0]:X8})");
    else if (pointers.Count > 0)
        Console.WriteLine($"{symbol} seems to live in the modified game at {(pointers.Count > 1 ? "possible " : "")}address{(pointers.Count > 1 ? "es" : "")} {string.Join(", ", pointers.Select(addr => $"{addr:X8}{(addr == symbol.Address ? " (original)" : "")}"))}");
    else
        Console.WriteLine($"{symbol} could not be found in modified game.");
}