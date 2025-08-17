using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace RomSymbolFinder
{
    internal class Symbol
    {
        public string Name { get; set; }
        public UInt32 Address { get; set; }
        public UInt32 Size { get; set; }
        public char Type { get; set; }

        public Symbol(string name, UInt32 address, UInt32 size, char type)
        {
            Name = name;
            Address = address;
            Size = size;
            Type = type;
        }

        public override string ToString()
        {
            return $"{Address.ToString("X8")} {Type} {Size.ToString("X8")} {Name}";
        }

        public static Symbol FromString(string sym)
        {
            //02000000 g 00000000 gHeap
            var parts = sym.Split(' ');
            if (parts.Length < 4)
                throw new ArgumentException("Invalid symbol format");
            if (!UInt32.TryParse(parts[0], System.Globalization.NumberStyles.HexNumber, null, out UInt32 address))
                throw new ArgumentException("Invalid address format");
            if (!UInt32.TryParse(parts[2], System.Globalization.NumberStyles.HexNumber, null, out UInt32 size))
                throw new ArgumentException("Invalid size format");
            return new Symbol(parts[3], address, size, parts[1][0]);
        }
    }

    internal class GBASymbol : Symbol
    {
        public GBASymbol(Symbol symbol)
            : this(symbol.Name, symbol.Address, symbol.Size, symbol.Type) { }
        public GBASymbol(string name, UInt32 address, UInt32 size, char type)
            : base(name, address, size, type) { }

        public override string ToString()
        {
            return $"[{Domain}] {Address:X8} {Type} {Size:X8} {Name}";
        }

        public UInt32 ThumbAddress => Address;// | (uint)(Name[0] <= 'Z' ? 1 : 0);

        public enum GBAMemoryDomain
        {
            Invalid = 0x00,
            EWRAM = 0x02,
            IWRAM = 0x03,
            ROM = 0x08
        }

        public GBAMemoryDomain Domain => GetMemoryDomain(Address);

        public static GBAMemoryDomain GetMemoryDomain(UInt32 address)
        {
            return (address / 0x01000000) switch
            {
                0x02 => GBAMemoryDomain.EWRAM,
                0x03 => GBAMemoryDomain.IWRAM,
                0x08 or 0x09 => GBAMemoryDomain.ROM,
                _ => GBAMemoryDomain.Invalid,
            };
        }
    }
}
