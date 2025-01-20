using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using Intel.RealSense;
using OpenCvSharp;
using DlibDotNet;
using OpenCvSharp.Extensions;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace NasionXYZ
{
    class Program
    {
        private static TcpClient? tcpClient;
        private static NetworkStream? stream;
        private static Thread? tcpThread;
        private static bool running = true;
        private static bool moving = false;
        private static double x = 0.0, y = 0.0, z = 0.0;

        // Previous readings for XYZ coordinates
        private static double lastX = double.NaN;
        private static double lastY = double.NaN;
        private static double lastZ = double.NaN;

        static void Main(string[] args)
        {
            tcpThread = new Thread(new ThreadStart(InitializeTcpConnection));
            tcpThread.Start();

            InputXYZFromSerial();
            //RunNasionXYZ();
            
            tcpThread.Join();
            Console.WriteLine("Program terminated.");
        }

       private static void InitializeTcpConnection()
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
            // Continuously check for incoming messages
            if (stream?.DataAvailable == true)
            {
                byte[] buffer = new byte[1024];
                int bytesRead = stream.Read(buffer, 0, buffer.Length);
                string message = Encoding.ASCII.GetString(buffer, 0, bytesRead);
                ParseString(message); // Parse incoming message
            }

            // If XYZ is not available, set ALIVEJOG to 0
            if (double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(z))
            {
                SendCommand("ALIVEJOG 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0");
            }
            else
            {
                SendCommand(moving ? "ALIVEJOG 20.0 20.0 20.0 20.0 20.0 20.0 20.0 20.0 20.0" : "ALIVEJOG 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0");
                        Thread.Sleep(1000);
                        moving = false;
            }

            Thread.Sleep(1000); // Wait before the next command
        }
    }
    catch (SocketException ex)
    {
        Console.WriteLine("Socket error: " + ex.Message);
    }
    catch (Exception ex)
    {
        Console.WriteLine("General TCP Error: " + ex.Message);
    }
    finally
    {
        // Clean up resources
        stream?.Close();
        tcpClient?.Close();
        Console.WriteLine("TCP connection closed.");
    }
}


        private static void InputXYZFromSerial()
        {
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
                    SendCoordinatesToIrc(x, y, z); // Send move command immediately after new input
                }
                else
                {
                    Console.WriteLine("Invalid input. Please enter coordinates in the format: X,Y,Z");
                }
            }
        }

        private static double Map(double value, double sourceMin, double sourceMax, double targetMin, double targetMax)
        {
            return (targetMax - targetMin) * (value - sourceMin) / (sourceMax - sourceMin) + targetMin;
        }

        private static void RunNasionXYZ()
        {
            string shapePredictorPath = "C:\\Users\\Rin\\Documents\\GitHub\\GradSchool\\XYZsimulation\\shape_predictor_68_face_landmarks.dat";

            if (!File.Exists(shapePredictorPath))
            {
                Console.WriteLine($"Error: {shapePredictorPath} not found.");
                return;
            }

            // Initialize RealSense pipeline
            using var pipeline = new Pipeline();
            using var config = new Config();
            config.EnableStream(Intel.RealSense.Stream.Color, 640, 480, Format.Bgr8, 30);
            config.EnableStream(Intel.RealSense.Stream.Depth, 640, 480, Format.Z16, 30);
            var profile = pipeline.Start(config);

            var depthProfile = profile.GetStream(Intel.RealSense.Stream.Depth).As<VideoStreamProfile>(); var depthIntrinsics = depthProfile.GetIntrinsics();
            var faceDetector = Dlib.GetFrontalFaceDetector();
            var shapePredictor = ShapePredictor.Deserialize(shapePredictorPath);

            // Set the point (0, 0, 1) in 3D space
            float[] point3D = { 0.0f, 0.0f, 1.0f };

            // Variable to track the last time coordinates were sent
            DateTime lastSendTime = DateTime.Now;

            while (true)
            {
                using var frames = pipeline.WaitForFrames();
                using var colorFrame = frames.ColorFrame;
                using var depthFrame = frames.DepthFrame;

                if (colorFrame == null || depthFrame == null)
                    continue;

                var colorMat = new Mat(colorFrame.Height, colorFrame.Width, MatType.CV_8UC3);
                colorFrame.CopyTo(colorMat.Data);

                // Detect faces
                using var bitmap = BitmapConverter.ToBitmap(colorMat);
                string tempFilePath = Path.GetTempFileName() + ".png";
                bitmap.Save(tempFilePath);

                using var dlibImage = Dlib.LoadImage<RgbPixel>(tempFilePath);
                var faces = faceDetector.Operator(dlibImage);

                foreach (var face in faces)
                {
                    var shape = shapePredictor.Detect(dlibImage, face);
                    var landmarks = new OpenCvSharp.Point[68];

                    for (uint i = 0; i < shape.Parts; i++)
                    {
                        var point = shape.GetPart(i);
                        landmarks[i] = new OpenCvSharp.Point(point.X, point.Y);
                    }

                    var nasion = landmarks[27]; // Nasion landmark

                    // Get the depth value at the nasion position
                    float depthValue = depthFrame.GetDistance(nasion.X, nasion.Y);
                    float[] nasion3D = DeprojectPixelToPoint(depthIntrinsics, new float[] { (float)nasion.X, (float)nasion.Y }, depthValue);

                    // Draw a circle at the nasion location
                    Cv2.Circle(colorMat, nasion, 5, Scalar.Red, -1);

                    //Console.WriteLine($"Nasion Location: X={nasion3D[0]:F1}, Y={nasion3D[1]:F1}, Z={nasion3D[2]:F1}");

                    //string detectedXYZ = $"CMD Move Cart {nasion3D[0]} {nasion3D[1]} {nasion3D[2]} 0 0 0 100";
                    //Console.WriteLine(detectedXYZ);

                    /*double X = (nasion3D[0] * 100);
                    double Y = (nasion3D[1] * -100) + 300;
                    double Z = (nasion3D[2] * 100) + 100;*/

                    // Map the coordinates first
                    double mappedX = Map(nasion3D[0], -4.0, 4.0, -300, 300);
                    double mappedY = Map(nasion3D[1], 4.0, -4.0, 200, 500);
                    double mappedZ = Map(nasion3D[2], -4.0, 10.0, 0, 400);

                    // Format the coordinates to whole numbers (no decimals)
                    double adjustedX = Math.Round(mappedZ, 0);
                    double adjustedY = Math.Round(mappedX, 0);
                    double adjustedZ = Math.Round(mappedY, 0);

                    string detectedXYZ = $"CMD Move Cart {adjustedX} {adjustedY} {adjustedZ} 0 0 0 100";
                    //Console.WriteLine(detectedXYZ);

                    // Check if the adjusted coordinates are the same as the last sent ones
                    /*if (adjustedX == lastX && adjustedY == lastY && adjustedZ == lastZ)
                    {
                        Console.WriteLine("Same XYZ coordinates as the previous command, skipping move command.");
                        continue; // Skip sending the command if XYZ coordinates are the same
                    }*/

                    if (!double.IsNaN(adjustedX) && !double.IsNaN(adjustedY) && !double.IsNaN(adjustedZ))
                    {
                        // Check if 2 seconds have passed since the last send
                        if ((DateTime.Now - lastSendTime).TotalSeconds >= 3)
                        {
                            SendCoordinatesToIrc(adjustedX, adjustedY, adjustedZ);
                            lastSendTime = DateTime.Now; // Update the last send time

                            // Update the last sent coordinates
                            lastX = adjustedX;
                            lastY = adjustedY;
                            lastZ = adjustedZ;
                        }
                    }

                    else
                    {
                        //Console.WriteLine("Invalid XYZ coordinates, skipping move command.");
                    }
                }

                // Draw the (0, 0, 1) point
                var pixelCoordinates = ProjectPointToPixel(depthIntrinsics, point3D);
                Cv2.Circle(colorMat, new OpenCvSharp.Point(pixelCoordinates[0], pixelCoordinates[1]), 5, Scalar.Blue, -1); // Blue circle for (0, 0, 1)

                Cv2.ImShow("Color Frame", colorMat);
                if (Cv2.WaitKey(1) == 27) // Press ESC to exit
                    break;
            }

            // Clean up
            stream?.Close();
            tcpClient?.Close();
            Console.WriteLine("TCP connection closed.");
        }
        public static float[] DeprojectPixelToPoint(Intrinsics intrinsics, float[] pixel, float depth)
        {
            float[] point = new float[3];
            if (depth > 0)
            {
                point[0] = (pixel[0] - intrinsics.ppx) * depth / intrinsics.fx;
                point[1] = (pixel[1] - intrinsics.ppy) * depth / intrinsics.fy;
                point[2] = depth;
            }
            else
            {
                point[0] = point[1] = point[2] = float.NaN;
            }
            return point;
        }

        public static float[] ProjectPointToPixel(Intrinsics intrinsics, float[] point)
        {
            float[] pixel = new float[2];

            if (point[2] > 0) // Ensure the depth is valid
            {
                pixel[0] = (point[0] * intrinsics.fx / point[2]) + intrinsics.ppx; // x pixel coordinate
                pixel[1] = (point[1] * intrinsics.fy / point[2]) + intrinsics.ppy; // y pixel coordinate
            }
            else
            {
                pixel[0] = pixel[1] = float.NaN; // Invalid depth, return NaN
            }

            return pixel;
        }

        private static void SendCoordinatesToIrc(double x, double y, double z)
        {
            // Constant ABC values
            const double A = 90;
            const double B = 180;
            const double C = 45;

            string moveCommand = $"CMD Move Cart {x} {y} {z} {A} {B} {C} 0 0 0 100";
            SendCommand(moveCommand);
            moving = true; // Mark as moving when a move command is sent
            Console.WriteLine(moveCommand);
            
        }

        private static void SendCommand(string command)
        {
            string fullCommand = $"CRISTART 0 {command} CRIEND\n";
            byte[] data = Encoding.ASCII.GetBytes(fullCommand);
            stream?.Write(data, 0, data.Length);
            //Console.WriteLine(fullCommand);
        }
        private static void ParseString(string msg)
        {
            try
            {
                // Split the string into parts
                string[] parts = msg.Split(' ');
                if ((parts.Length < 3) || (parts[0] != "CRISTART")) return; // Check for the correct start token

                // The start token is followed by the command number and the message type
                string msgType = parts[2];

                switch (msgType)
                {
                    case "EXECACK":
                        Console.WriteLine("Program finished");
                        break;
                    case "EXECEND":
                        moving = false; // Robot has finished moving
                        Console.WriteLine("Robot finished moving.");
                        break;
                    default:
                        Console.WriteLine($"Received message: {msg}"); // Log other messages if needed
                        break;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("Parse Error: " + ex.Message);
            }
        }
    }
}
