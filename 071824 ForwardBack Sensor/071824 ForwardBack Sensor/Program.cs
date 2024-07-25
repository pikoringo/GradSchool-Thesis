using System;
using System.IO.Ports;
using System.Net.Sockets;
using System.Text;
using System.Threading;

class Program
{
    private const string ArduinoPortName = "COM3"; // Replace with your Arduino's serial port name
    private const int ArduinoBaudRate = 9600; // Should match the baud rate in your Arduino sketch
    private static SerialPort? arduinoPort;
    private static TcpClient? tcpClient;
    private static NetworkStream? stream;
    private static Thread? tcpThread;
    private static Thread? arduinoThread;
    private static bool running = true;
    private static string? previousInData = null;
    private static string currentCommand = "ALIVEJOG 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0";

    static void Main(string[] args)
    {
        // Initialize and start the TCP thread
        tcpThread = new Thread(new ThreadStart(TcpCommunication));
        tcpThread.Start();

        // Initialize and start the Arduino thread
        arduinoThread = new Thread(new ThreadStart(ArduinoCommunication));
        arduinoThread.Start();

        Console.WriteLine("Press any key to exit.");
        Console.ReadKey();
        running = false;

        tcpThread.Join();
        arduinoThread.Join();
        Console.WriteLine("Program terminated.");
    }

    private static void TcpCommunication()
    {
        try
        {
            tcpClient = new TcpClient("127.0.0.1", 3920); // Connect to the robot control
            stream = tcpClient.GetStream();
            Console.WriteLine("TCP connection established.");

            while (running)
            {
                // Construct the message based on the current command
                string message = $"CRISTART 1234 {currentCommand} CRIEND\n";
                byte[] data = Encoding.ASCII.GetBytes(message);
                stream.Write(data, 0, data.Length);
                Console.WriteLine($"Sent to robot control: {message.Trim()}");

                Thread.Sleep(100); // Send the command message every second
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("TCP Error: " + ex.Message);
        }
        finally
        {
            if (stream != null)
                stream.Close();
            if (tcpClient != null)
                tcpClient.Close();
            Console.WriteLine("TCP connection closed.");
        }
    }

    private static void ArduinoCommunication()
    {
        try
        {
            arduinoPort = new SerialPort(ArduinoPortName, ArduinoBaudRate);
            arduinoPort.DataReceived += new SerialDataReceivedEventHandler(DataReceivedHandler);
            arduinoPort.Open();
            Console.WriteLine("Serial port opened.");

            while (running)
            {
                //Thread.Sleep(100); // Small delay to prevent high CPU usage
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.WriteLine("Unauthorized access to COM port: " + ex.Message);
            Console.WriteLine("Please check port availability and permissions.");
        }
        catch (Exception ex)
        {
            Console.WriteLine("Serial Port Error: " + ex.Message);
        }
        finally
        {
            if (arduinoPort != null && arduinoPort.IsOpen)
                arduinoPort.Close();
            Console.WriteLine("Serial port closed.");
        }
    }

    private static void DataReceivedHandler(object sender, SerialDataReceivedEventArgs e)
    {
        if (arduinoPort != null)
        {
            string inData = arduinoPort.ReadLine().Trim(); // Read a line of data from Arduino

            if (inData != previousInData)
            {
                Console.WriteLine("Data Received from Arduino: " + inData);
                previousInData = inData;

                // Update current command based on Arduino input
                if (inData == "0")
                {
                    currentCommand = "CMD MotionTypeCartTool";
                    Console.WriteLine("Command updated to cart tool mode.");
                    //Thread.Sleep(100);
                    currentCommand = "ALIVEJOG 0.0 0.0 10.0 0.0 0.0 0.0 0.0 0.0 0.0";
                    Console.WriteLine("Command updated to move Z+.");
                }
                else if (inData == "2")
                {
                    currentCommand = "ALIVEJOG 0.0 0.0 -10.0 0.0 0.0 0.0 0.0 0.0 0.0";
                    Console.WriteLine("Command updated to: " + currentCommand);
                }
                else
                {
                    currentCommand = "ALIVEJOG 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0";
                    Console.WriteLine("Command updated to: " + currentCommand);
                }
            }
        }
    }
}