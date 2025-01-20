//
// Birth: December 26, 2024
// Confirm with TargetPoint program the X and Y centerpoint
// This program shows the camera view, with a center dot
// Move robot arm to XYZ location, and adjust camera so that the center dot touches the end effector
//

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.IO.Ports;
using System.Net;
using Microsoft.VisualBasic;
using System.Net.NetworkInformation;
using Intel.RealSense;
using OpenCvSharp;
using DlibDotNet;
using OpenCvSharp.Extensions;
using System.IO;

namespace NasionXYZ
{
    class XYZsim
    {
        private static TcpClient? tcpClient;
        private static NetworkStream? stream;
        private static Thread? tcpThread;
        private static bool running = true;
        private static bool moving = false;
        private static bool ready = false;
        private static double x = 0.0, y = 0.0, z = 0.0;
        public bool flagConnected = false;

        // Arduino Connection
        private const string ArduinoPortName = "COM3"; // Replace with your Arduino's serial port name
        private const int ArduinoBaudRate = 9600; // Should match the baud rate in your Arduino sketch
        private static SerialPort? arduinoPort;
        private static Thread? arduinoThread;
        private static double zMotion = double.NaN;
        private static string? previousInData = null;

        // Previous readings for XYZ coordinates
        private static double lastX = double.NaN;
        private static double lastY = double.NaN;
        private static double lastZ = double.NaN;

        // Previous readings for XYZ coordinates
        private static double robotX = double.NaN;
        private static double robotY = double.NaN;
        private static double robotZ = double.NaN;

        //Left Ear to Right Ear data
        private static double EarX = double.NaN;
        private static double EarY = double.NaN;
        private static double EarAngle = double.NaN;

        //Initial Target Point
        private static double TargetAngle = 45;
        private static double TargetY = double.NaN;
        private static double TargetX = double.NaN;
        private static double TargetA = double.NaN;
        private static double TargetB = double.NaN;

        private Thread commThread;
        private bool flagStopRequest = false;
        private bool flagThreadWriteRunning = false;
        private bool flagThreadReadRunning = false;

        public double[] posJointsSetPoint = new double[9];
        public double[] posJointsCurrent = new double[9];
        public double[] posCartesian = new double[6];
        public string errorString = "n/a";
        public int[] errorCodes = new int[9];           // error codes for 6 robot arm joints and 3 gripper joints
        public int supplyVoltage = 0;                   // in mV
        public int[] currentJoints = new int[9];        // in mA
        public int currentAll = 0;                      // in mA
        public ulong digialInputs = 0;                  // bitfield
        public ulong digialOutputs = 0;                 // bitfield
        public double overrideValue = 40.0;             // the robots override
        public int emergencyStopStatus = 0;             // Bit1: MainRelais Bit2: ES-Button Bit3: Periphery
        public int statusCnt = -1;

        double[] lastNasionXYZ = new double[3]; // To store last received XYZ values
        bool nasionXYZUpdated = false; // Flag to track if nasionXYZ is updated
        private static DateTime lastPosUpdate = DateTime.Now;

        static void Main(string[] args)
        {

            RunNasionXYZ();
            //MovementChecker();

        }


        private static double Map(double value, double sourceMin, double sourceMax, double targetMin, double targetMax)
        {
            return (targetMax - targetMin) * (value - sourceMin) / (sourceMax - sourceMin) + targetMin;
        }

        private static void RunNasionXYZ()
        {
            while (running)
            {
                string shapePredictorPath = "C:\\Users\\czary\\source\\repos\\NasionDetection1\\shape_predictor_68_face_landmarks.dat";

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
                DateTime lastMovementTime = DateTime.Now;

                while (true)
                {
                    using var frames = pipeline.WaitForFrames();
                    using var colorFrame = frames.ColorFrame;
                    using var depthFrame = frames.DepthFrame;

                    if (colorFrame == null || depthFrame == null)
                        continue;

                    var colorMat = new Mat(colorFrame.Height, colorFrame.Width, MatType.CV_8UC3);
                    colorFrame.CopyTo(colorMat.Data);
                    // Mirror the colorMat horizontally
                    Cv2.Flip(colorMat, colorMat, FlipMode.Y);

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

                        // Nasion (landmark index 27 in 68-point model)
                        var nasion = landmarks[27];
                        // Left ear (landmark index 1)
                        var leftEar = landmarks[1];
                        // Right ear (landmark index 15)
                        var rightEar = landmarks[15];

                        // Midpoint of ears in 3D
                        var midpoint = new OpenCvSharp.Point(
                            (int)((leftEar.X + rightEar.X) / 2),
                            (int)((leftEar.Y + rightEar.Y) / 2)
                        );

                        float depthValue = depthFrame.GetDistance(nasion.X, nasion.Y);
                        float[] nasion3D = DeprojectPixelToPoint(depthIntrinsics, new float[] { (float)nasion.X, (float)nasion.Y }, depthValue);
                        // Draw a circle at the nasion location
                        //Cv2.Circle(colorMat, nasion, 5, Scalar.Red, -1);
                        Cv2.Circle(colorMat, midpoint, 3, Scalar.Red, -1);
                        //Cv2.Circle(colorMat, leftEar, 5, Scalar.Blue, -1);
                        //Cv2.Circle(colorMat, rightEar, 5, Scalar.Blue, -1);

                        //Console.WriteLine($"Nasion Location: X={nasion3D[0]:F1}, Y={nasion3D[1]:F1}, Z={nasion3D[2]:F1}");
                        //Console.WriteLine($"Left Ear: ({leftEar.X}, {leftEar.Y}), Right Ear: ({rightEar.X}, {rightEar.Y})");
                        //Console.WriteLine($"Calculated Midpoint: ({midpoint.X}, {midpoint.Y})");

                        //Calculate ear tilt (angle)
                        EarX = rightEar.X - leftEar.X;
                        EarY = rightEar.Y - leftEar.Y;
                        EarAngle = Math.Atan(EarY / EarX);
                        //Console.WriteLine($"Calculated Angle: ({EarAngle})");

                        //Target Point Calculation
                        TargetA = (100) * (Math.Sin(EarAngle));
                        TargetB = (200) * (Math.Cos(EarAngle));
                        if (rightEar.Y > leftEar.Y)
                        {
                            TargetAngle = 36 - (EarAngle * 180 / Math.PI);
                        }
                        else if (leftEar.Y > rightEar.Y)
                        {
                            TargetAngle = 36 - (EarAngle * 180 / Math.PI);
                        }
                        else
                        {
                            TargetAngle = 36;
                        }

                        double inRadians = TargetAngle * Math.PI / 180;
                        //Console.WriteLine($"Calculated Angle: ({TargetAngle})");
                        TargetX = midpoint.X - (TargetB * Math.Tan(inRadians));
                        TargetY = midpoint.Y - TargetB; // Y is negative upwards
                        var Target = new OpenCvSharp.Point(
                            (int)(TargetX),
                            (int)(TargetY)
                        );

                        float TdepthValue = depthFrame.GetDistance(Target.X, Target.Y);
                        float[] Target3D = DeprojectPixelToPoint(depthIntrinsics, new float[] { (float)nasion.X, (float)nasion.Y }, TdepthValue);

                        //Console.WriteLine($"Target Location: X={Target3D[0]:F1}, Y={Target3D[1]}:F1, Z={Target3D[2]}");

                        Cv2.Circle(colorMat, Target, 5, Scalar.Blue, -1);

                        // Map the coordinates first
                        //double mappedX = Map(nasion3D[0], -3.0, 3.0, -50, 550); //-2,3,100,400
                        //double mappedY = Map(nasion3D[1], 2.0, -2.0, 100, 500); //2,-2,200,400
                        //double mappedZ = Map(nasion3D[2], 0.0, 3.0, -100, 200); //-4,4,-200,100

                        // Map the coordinates first
                        double mappedX = Map(Target3D[0], -3.0, 3.0, -50, 550); //-2,3,100,400
                        double mappedY = Map(Target3D[1], 2.0, -2.0, 100, 500); //2,-2,200,400
                        double mappedZ = 0; //-4,4,-200,100

                        // Format the coordinates to iRC XYZ
                        double adjustedX = Math.Round(mappedX, 0);
                        double adjustedY = Math.Round(mappedZ, 0);
                        double adjustedZ = Math.Round(mappedY, 0);
                        double adjustedAngle = Math.Round(TargetAngle, 0);

                        string detectedXYZ = $"CMD Move Cart {adjustedX} {adjustedY} {adjustedZ} 0 0 0 100";

                        //Console.WriteLine(detectedXYZ);
                        //Console.WriteLine($"Nasion XYZ: [X: {nasion3D[0]:0.0}, Y: {nasion3D[1]:0.0}, Z: {nasion3D[2]:0.0}]");

                        //Console.WriteLine("mappedY before rounding: " + mappedX);
                        //Console.WriteLine("adjustedZ: " + nasion3D[0]);

                    }

                    // Draw the (0, 0, 1) point
                    var pixelCoordinates = ProjectPointToPixel(depthIntrinsics, point3D);

                    float[] robot3D = { (float)robotX, (float)robotY, (float)robotZ };
                    var robotPixel = ProjectPointToPixel(depthIntrinsics, robot3D);

                    Cv2.Circle(colorMat, new OpenCvSharp.Point(pixelCoordinates[0], pixelCoordinates[1]), 5, Scalar.Blue, -1); // Blue circle for (0, 0, 1)
                    //Cv2.Circle(colorMat, new OpenCvSharp.Point(robotPixel[0], robotPixel[1]), 5, Scalar.Green, -1); // Green circle for robot XYZ

                    Cv2.ImShow("Color Frame", colorMat);
                    if (Cv2.WaitKey(1) == 27) // Press ESC to exit
                        break;
                }

                // Clean up
                stream?.Close();
                tcpClient?.Close();
                Console.WriteLine("TCP connection closed.");
            }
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

        static float[] ProjectPointTo2D(Intrinsics intrinsics, float[] point3D)
        {
            float[] pixel = new float[2];
            pixel[0] = (point3D[0] * intrinsics.fx / point3D[2]) + intrinsics.ppx;
            pixel[1] = (point3D[1] * intrinsics.fy / point3D[2]) + intrinsics.ppy;
            return pixel;
        }


    }
}
