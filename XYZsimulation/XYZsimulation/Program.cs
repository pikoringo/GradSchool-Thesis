using System;
using System.Net.Sockets;
using System.Text;
using System.Threading;

class Program
{
    private static TcpClient? tcpClient;
    private static NetworkStream? stream;
    private static Thread? tcpThread;
    private static bool running = true;
    private static double x = 0.0, y = 0.0, z = 0.0;

    static void Main(string[] args)
    {
        // Initialize and start the TCP thread
        tcpThread = new Thread(new ThreadStart(TcpCommunication));
        tcpThread.Start();

        // Get user input for XYZ coordinates
        while (running)
        {
            Console.WriteLine("Enter X, Y, Z coordinates (or type 'exit' to quit):");
            string input = Console.ReadLine();

            if (input?.ToLower() == "exit")
            {
                running = false;
                break;
            }

            var coordinates = input?.Split(',');

            if (coordinates != null && coordinates.Length == 3 &&
                double.TryParse(coordinates[0], out x) &&
                double.TryParse(coordinates[1], out y) &&
                double.TryParse(coordinates[2], out z))
            {
                Console.WriteLine($"Coordinates set to: X={x}, Y={y}, Z={z}");
            }
            else
            {
                Console.WriteLine("Invalid input. Please enter coordinates in the format: X,Y,Z");
            }
        }

        tcpThread.Join();
        Console.WriteLine("Program terminated.");
    }

    private static void TcpCommunication()
    {
        try
        {
            tcpClient = new TcpClient("127.0.0.1", 3920);
            stream = tcpClient.GetStream();
            Console.WriteLine("TCP connection established.");

            // Send initialization commands
            SendCommand("MESSAGE CPRog Version V902-13-040");
            SendCommand("MESSAGE Configuration: \"igus REBEL-5DOF\" Type: \"REBEL-5DOF-01\" Gripper: \"\"");
            SendCommand("VelocitySetting: \"0\"");
            SendCommand("CMD Active true");

            while (running)
            {
                // Continuously send ALIVEJOG command
                SendCommand("ALIVEJOG 0 0 0 0");

                // Check for new XYZ values
                if (x != 0.0 || y != 0.0 || z != 0.0)
                {
                    SendMoveCartCommand(x, y, z);
                }

                Thread.Sleep(1000); // Wait before the next command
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

    private static void SendCommand(string command)
    {
        string fullCommand = $"CRISTART 0 {command} CRIEND\n";
        byte[] data = Encoding.ASCII.GetBytes(fullCommand);
        stream?.Write(data, 0, data.Length);
        //Console.WriteLine($"Sent to robot control: {fullCommand.Trim()}");
    }

    private static void SendMoveCartCommand(double x, double y, double z)
    {
        // Constant ABC values
        const double A = 90;
        const double B = 180;
        const double C = 45;

        string moveCommand = $"CMD Move Cart {x} {y} {z} {A} {B} {C} 0 0 0 100";
        SendCommand(moveCommand);
    }
}
