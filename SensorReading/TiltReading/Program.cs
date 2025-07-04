using System;
using System.IO.Ports;
using System.Threading;
using System.Timers;

class Program
{
    private static SerialPort serialPort;
    private static System.Timers.Timer requestTimer;

    private static int baselineSamples = 50; // 5 seconds if timer interval = 100ms
    private static int baselineCount = 0;
    private static double baselineCh0 = 0;
    private static double baselineCh1 = 0;
    private static bool baselineReady = false;

    private static double tiltTolerance = 0.1; // Allowable deviation from 0.5 (10%) for even load

    static void Main(string[] args)
    {
        // Configure serial port
        serialPort = new SerialPort("COM4", 38400, Parity.None, 8, StopBits.One);
        serialPort.ReadTimeout = 500;
        serialPort.WriteTimeout = 500;

        try
        {
            serialPort.Open();
            Console.WriteLine("Serial port opened.");

            SendInitializationCommands();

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
        byte checksum1 = (byte)((0x44 + 0x0A + 0x01 + 0x00) & 0xFF);
        byte[] cmd1 = new byte[] { 0x44, 0x0A, 0x01, checksum1, 0x00 };
        serialPort.Write(cmd1, 0, cmd1.Length);
        Thread.Sleep(50);
        byte[] response1 = new byte[7];
        int readBytes1 = serialPort.Read(response1, 0, 7);
        Console.WriteLine("Response 1: " + BitConverter.ToString(response1, 0, readBytes1));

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
            byte checksum = (byte)((0x04 + 0x03 + 0x00) & 0xFF);
            byte[] request = new byte[] { 0x04, 0x03, 0x00, checksum, 0x00, 0x00, 0x01 };
            serialPort.Write(request, 0, request.Length);

            byte[] response = new byte[9];
            int bytesRead = serialPort.Read(response, 0, 9);

            if (bytesRead == 9)
            {
                int ts0 = response[5] + (response[6] << 8); // Channel 0
                int ts1 = response[7] + (response[8] << 8); // Channel 1

                if (!baselineReady)
                {
                    baselineCh0 += ts0;
                    baselineCh1 += ts1;
                    baselineCount++;

                    Console.WriteLine($"Baseline collecting... ({baselineCount}/{baselineSamples})");

                    if (baselineCount >= baselineSamples)
                    {
                        baselineCh0 /= baselineSamples;
                        baselineCh1 /= baselineSamples;
                        baselineReady = true;
                        Console.WriteLine($"Baseline set: Ch0={baselineCh0:F2}, Ch1={baselineCh1:F2}");
                    }
                }
                else
                {
                    double adjustedCh0 = ts0 - baselineCh0;
                    double adjustedCh1 = ts1 - baselineCh1;

                    // Prevent negative values if noise goes below baseline
                    adjustedCh0 = Math.Max(0, adjustedCh0);
                    adjustedCh1 = Math.Max(0, adjustedCh1);

                    double totalLoad = adjustedCh0 + adjustedCh1;

                    if (totalLoad > 50)
                    {
                        double normCh0 = adjustedCh0 / totalLoad;
                        double normCh1 = adjustedCh1 / totalLoad;

                        //Console.WriteLine($"Adjusted: Ch0={adjustedCh0:F2}, Ch1={adjustedCh1:F2} | Normalized: Ch0={normCh0:F2}, Ch1={normCh1:F2}");

                        double expected = 0.5;

                        if (Math.Abs(normCh0 - expected) > tiltTolerance)
                        {
                            if (normCh0 > normCh1)
                            {
                                Console.WriteLine("Load is tilted towards Channel 0");
                            }
                            else
                            {
                                Console.WriteLine("Load is tilted towards Channel 1");
                            }
                        }
                        else
                        {
                            Console.WriteLine("Load is even.");
                        }
                    }
                    else
                    {
                        Console.WriteLine("No load.");
                    }
                }

                //Console.WriteLine($"Raw: Channel 0: {ts0}, Channel 1: {ts1}");
            }
            else
            {
                Console.WriteLine($"Warning: expected 9 bytes but got {bytesRead}");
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
