using System.IO.Ports;

namespace VComDriver.Core.Model;

/// <summary>Line settings used when the engine opens a real (physical) serial port.</summary>
public sealed class SerialSettings
{
    public int BaudRate { get; set; } = 9600;
    public int DataBits { get; set; } = 8;
    public Parity Parity { get; set; } = Parity.None;
    public StopBits StopBits { get; set; } = StopBits.One;
    public Handshake Handshake { get; set; } = Handshake.None;

    public SerialSettings Clone() => (SerialSettings)MemberwiseClone();

    public override string ToString()
    {
        var parity = Parity switch
        {
            Parity.None => "N",
            Parity.Even => "E",
            Parity.Odd => "O",
            Parity.Mark => "M",
            _ => "S",
        };
        var stop = StopBits switch
        {
            StopBits.Two => "2",
            StopBits.OnePointFive => "1.5",
            _ => "1",
        };
        return $"{BaudRate} {DataBits}{parity}{stop}";
    }
}
