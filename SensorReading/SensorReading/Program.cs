using System;
using System.IO.Ports;
using System.Timers;
using System.Collections.Generic;

class Program
{
    static SerialPort serialPort;
    static List<byte> buffer = new List<byte>();
    static System.Timers.Timer requestTimer;

    static void Main(string[] args)
    {
        serialPort = new SerialPort("COM4", 38400, Parity.None, 8, StopBits.One);
        serialPort.Handshake = Handshake.None;

        serialPort.DataReceived += SerialPort_DataReceived;
        serialPort.ReadTimeout = 500;

        try
        {
            serialPort.DtrEnable = true;
            serialPort.RtsEnable = true;
            serialPort.Open();
            Console.WriteLine("Serial port opened.");

            // Set up timer to send request every 100ms
            requestTimer = new System.Timers.Timer(100); // in milliseconds
            requestTimer.Elapsed += SendRequest;
            requestTimer.Start();

            Console.WriteLine("Started continuous data request...");
            Console.ReadLine(); // Keep console open
        }
        catch (Exception ex)
        {
            Console.WriteLine("Error: " + ex.Message);
        }
    }

    private static void SendRequest(object sender, ElapsedEventArgs e)
    {
        if (serialPort.IsOpen)
        {
            byte checksum = (byte)(0x04 + 0x03 + 0x00);
            byte[] request = new byte[] { 0x04, 0x03, 0x00, checksum };
            //byte[] request = new byte[] { 0x04, 0x03, 0x00, 0x01, 0x08 };
            serialPort.Write(request, 0, request.Length);
        }
    }

    private static void SerialPort_DataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        int bytesToRead = serialPort.BytesToRead;
        byte[] temp = new byte[bytesToRead];
        serialPort.Read(temp, 0, bytesToRead);
        buffer.AddRange(temp);

        while (buffer.Count >= 7)
        {
            if (buffer[0] != 0x84)
            {
                buffer.RemoveAt(0); // discard until aligned
                continue;
            }
            byte[] frame = buffer.GetRange(0, 7).ToArray();
            buffer.RemoveRange(0, 7);

            int value = frame[5] + (frame[6] << 8); // Same as in Python
            //Console.WriteLine($"Value: {value}");
            Console.WriteLine($"Raw: {BitConverter.ToString(frame)}  ->  Value: {value}");
        }
    }
}
