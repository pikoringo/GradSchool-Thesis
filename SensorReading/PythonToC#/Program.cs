using System;
using System.IO.Ports;
using System.Threading;
using System.Timers;

class Program
{
    private static SerialPort serialPort;
    private static System.Timers.Timer requestTimer;

    static void Main(string[] args)
    {
        // Configure serial port
        serialPort = new SerialPort("COM4", 38400, Parity.None, 8, StopBits.One);
        serialPort.ReadTimeout = 500; // ms timeout for Read
        serialPort.WriteTimeout = 500;

        try
        {
            serialPort.Open();
            Console.WriteLine("Serial port opened.");

            // Send initialization commands
            SendInitializationCommands();

            // Setup timer for continuous requests every 1 second
            requestTimer = new System.Timers.Timer(100);
            requestTimer.Elapsed += SendRequest;
            requestTimer.AutoReset = true;
            requestTimer.Enabled = true;

            Console.WriteLine("Started continuous data request. Press Enter to stop...");
            Console.ReadLine();

            requestTimer.Stop();
            serialPort.Close();
            Console.WriteLine("Serial port closed. Program ended.");
        }
        catch (Exception ex)
        {
            Console.WriteLine("Exception: " + ex.Message);
        }
    }

    private static void SendInitializationCommands()
    {
        // Command 1
        byte checksum1 = (byte)((0x44 + 0x0A + 0x01 + 0x00) & 0xFF);
        byte[] cmd1 = new byte[] { 0x44, 0x0A, 0x01, checksum1, 0x00 };
        serialPort.Write(cmd1, 0, cmd1.Length);
        Thread.Sleep(50); // Wait for response
        byte[] response1 = new byte[7];
        int readBytes1 = serialPort.Read(response1, 0, 7);
        Console.WriteLine("Response 1: " + BitConverter.ToString(response1, 0, readBytes1));

        // Command 2
        byte checksum2 = (byte)((0x44 + 0x02 + 0x03 + 0x00 + 0x00 + 0x01) & 0xFF);
        byte[] cmd2 = new byte[] { 0x44, 0x02, 0x03, checksum2, 0x00, 0x00, 0x01 };
        serialPort.Write(cmd2, 0, cmd2.Length);
        Thread.Sleep(50);
        byte[] response2 = new byte[7];
        int readBytes2 = serialPort.Read(response2, 0, 7);
        Console.WriteLine("Response 2: " + BitConverter.ToString(response2, 0, readBytes2));
    }

    private static void SendRequest(object sender, ElapsedEventArgs e)
    {
        if (!serialPort.IsOpen) return;

        try
        {
            // Data request command: 7 bytes
            byte checksum = (byte)((0x04 + 0x03 + 0x00) & 0xFF);
            byte[] request = new byte[] { 0x04, 0x03, 0x00, checksum, 0x00, 0x00, 0x01 };
            serialPort.Write(request, 0, request.Length);

            // Read 7 bytes response
            byte[] response = new byte[7];
            int bytesRead = serialPort.Read(response, 0, 7);

            if (bytesRead == 7)
            {
                // Parse little endian value from last 2 bytes
                int value = response[5] + (response[6] << 8);
                //Console.WriteLine($"Value: {value} (Raw: {BitConverter.ToString(response)})");
                Console.WriteLine($"Value: {value}");
            }
            else
            {
                Console.WriteLine($"Warning: expected 7 bytes but got {bytesRead}");
            }
        }
        catch (TimeoutException)
        {
            Console.WriteLine("Read timeout");
        }
        catch (Exception ex)
        {
            Console.WriteLine("Error: " + ex.Message);
        }
    }
}
