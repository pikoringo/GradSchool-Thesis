//
// Tilt Correction v3: July 31, 2025
// When sensor detects load, record XYZ position "at contact",  if load is even, moving and goforward = false
// When tilted, CartTool Z moves backwards for 1s, record XYZ position "at tilt"
// CartTool X will also move depending on the tilt direction, record XYZ position "at end" position
// XYZ points from "at contact", "at tilt", and "at end" would theoretically create a right triangle figure
// Change in angle will the be calculated then added or subtracted to original angle
// After tilt correction, program loops back to goforward and tilt correction until load is even
//

using DlibDotNet;
using Intel.RealSense;
using Microsoft.VisualBasic;
using OpenCvSharp;
using OpenCvSharp.Dnn;
using OpenCvSharp.Extensions;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO.Ports;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Timers;

namespace XYZsimulation
{
    class XYZsim
    {
        private static TcpClient? tcpClient;
        private static NetworkStream? stream;
        private static Thread? tcpThread;
        private static bool running = true;
        private static bool moving = false;
        private static bool goforward = false;
        private static bool ready = false;
        private static double x = 0.0, y = 0.0, z = 0.0;
        public bool flagConnected = false;

        //For textile sensor
        private static Thread? sensorThread;
        private const string SensorPortName = "COM4"; // Replace with your serial port name
        private const int SensorBaudRate = 38400;
        static SerialPort serialPort;
        static List<byte> buffer = new List<byte>();
        static System.Timers.Timer requestTimer;
        private static double yMotion = double.NaN;
        private static double zMotion = double.NaN;
        private static double lastCartY = double.NaN;
        private static double lastCartZ = double.NaN;

        //For baseline calibration
        private static int baselineSamples = 50; // 5 seconds if timer interval = 100ms
        private static int baselineCount = 0;
        private static double baselineCh0 = 0;
        private static double baselineCh1 = 0;
        private static bool baselineReady = false;
        private static double loadThreshold = 1000;
        private static double tiltTolerance = 0.1; // Allowable deviation from 0.5 (10%) for even load

        //Tilt Correction
        enum TiltCorrectionState
        {
            None,
            StartCorrection,
            MoveX,
            GetEndPos,
            DoAngleCompensation
        }
        private static double normCh0 = 0;
        private static double normCh1 = 0;
        private static double totalLoad = 0;
        private static double Xcontact = 0;
        private static double Zcontact = 0; //Z at head contact
        private static double Xtilt = 0;
        private static double Ztilt = 0; //Z moved back at tilt
        private static double Xend = 0;
        private static double Yend = 0;
        private static double Zend = 0; //Z after adjusting
        private static double lastB;
        private static DateTime correctionStartTime;
        private static TiltCorrectionState tiltState = TiltCorrectionState.None;
        private static DateTime tiltStartTime;
        private static bool tiltDirectionIsCh0 = true; // true if towards Ch0, false if towards Ch1
        private static bool atContact = false; //reached contact position
        private static bool atTilt = false; //moved backwards
        private static bool atEnd = false;

        // Previous readings for XYZ coordinates
        private static double currentX = double.NaN, currentY = double.NaN, currentZ = double.NaN;
        private static double currentB = double.NaN;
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
        private static double adjustedAngle = double.NaN;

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
        private static bool positionUpdated = false;

        double[] lastNasionXYZ = new double[3]; // To store last received XYZ values
        bool nasionXYZUpdated = false; // Flag to track if nasionXYZ is updated
        private static DateTime lastPosUpdate = DateTime.Now;

        static void Main(string[] args)
        {
            // Initialize and start the TCP thread
            tcpThread = new Thread(new ThreadStart(InitializeTcpConnection));
            tcpThread.Start();

            //Initialize Textile Sensor
            sensorThread = new Thread(new ThreadStart(TextileSensorCommunication));
            sensorThread.Start();

            // Initialize and start the Arduino thread
            //arduinoThread = new Thread(new ThreadStart(ArduinoCommunication));
            //arduinoThread.Start();

            //InputXYZFromSerial();
            RunNasionXYZ();
            //MovementChecker();

            tcpThread.Join();
            Console.WriteLine("Program terminated.");
        }

        private static void InitializeTcpConnection()
        {
            try
            {
                tcpClient = new TcpClient("127.0.0.1", 3920); //simulation
                //tcpClient = new TcpClient("192.168.3.11", 3920); //cobot
                stream = tcpClient.GetStream();
                Console.WriteLine("TCP connection established.");

                // Send initialization commands
                SendCommand("MESSAGE CPRog Version V902-13-040");
                SendCommand("MESSAGE Configuration: \"igus REBEL-5DOF\" Type: \"REBEL-5DOF-01\" Gripper: \"\"");
                SendCommand("VelocitySetting: \"0\"");
                SendCommand("CMD Active true");
                SendCommand("CMD Enable");

                while (running)
                {
                    //Console.WriteLine(moving);
                    // Continuously check for incoming messages
                    if (stream?.DataAvailable == true)
                    {
                        //byte[] buffer = new byte[1024];
                        //int bytesRead = stream.Read(buffer, 0, buffer.Length);
                        //string message = Encoding.ASCII.GetString(buffer, 0, bytesRead);
                        //ParseString(message); // Parse incoming message
                        XYZsim xyzsim = new XYZsim();
                        //xyzsim.ReadPos();
                    }

                    if (!goforward)
                    {
                        SendCommand("ALIVEJOG 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0 0.0");
                    }

                    //changed from !moving
                    //if (moving)
                    //{
                    XYZsim obj = new XYZsim();
                    obj.ReadPos();
                    //obj.CheckPos();
                    //}



                    Thread.Sleep(500); // Wait before the next command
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
                    double filler = 36;
                    SendCoordinatesToIrc(x, y, z, filler); // Send move command immediately after new input
                    moving = true;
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
            while (running)
            {
                string shapePredictorPath = "C:\\Users\\Rin\\source\\repos\\GradSchool\\XYZsimulation\\shape_predictor_68_face_landmarks.dat";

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

                        //Calculate ear tilt (angle)
                        EarX = rightEar.X - leftEar.X;
                        EarY = rightEar.Y - leftEar.Y;
                        EarAngle = Math.Atan(EarY / EarX);
                        //Console.WriteLine($"Calculated Angle: ({EarAngle})");

                        //Target Point Calculation
                        TargetA = (100) * (Math.Sin(EarAngle));
                        TargetB = (150) * (Math.Cos(EarAngle));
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

                        // Actual setup
                        //double mappedX = Map(Target3D[0], -3.0, 3.0, 100, 700); //500 center
                        //double mappedY = Map(Target3D[1], 2.0, -2.0, 300, 700); //200 center
                        //double mappedZ = 0;

                        // Simulation only
                        double mappedX = Map(Target3D[0], -3.0, 3.0, 50, 400); //-2,3,100,400
                        double mappedY = Map(Target3D[1], 2.0, -2.0, 100, 500); //2,-2,200,400
                        double mappedZ = 0; //-4,4,-200,100

                        // Format the coordinates to iRC XYZ
                        double adjustedX = Math.Round(mappedX, 0);
                        double adjustedY = Math.Round(mappedZ, 0);
                        double adjustedZ = Math.Round(mappedY, 0);
                        adjustedAngle = Math.Round(TargetAngle, 0);

                        string detectedXYZ = $"CMD Move Cart {adjustedX} {adjustedY} {adjustedZ} 0 0 0 100";



                        if (!double.IsNaN(adjustedX) && !double.IsNaN(adjustedY) && !double.IsNaN(adjustedZ) && !moving)
                        {
                            if ((DateTime.Now - lastSendTime).TotalSeconds >= 1)
                            {
                                if ((adjustedX - lastX) < 5 &&
                                (adjustedY - lastY) < 5 &&
                                (adjustedZ - lastZ) < 5)
                                {
                                    //Console.WriteLine("Same XYZ coordinates as the previous command, skipping move command.");

                                    //moving = false;

                                    MovementChecker(lastMovementTime);
                                    //continue; // Skip sending the command if XYZ coordinates are the same
                                }

                                else
                                {
                                    SendCoordinatesToIrc(adjustedX, adjustedY, adjustedZ, adjustedAngle);
                                    lastSendTime = DateTime.Now; // Update the last send time

                                    // Update the last sent coordinates
                                    lastX = adjustedX;
                                    lastY = adjustedY;
                                    lastZ = adjustedZ;

                                    moving = true;
                                    lastMovementTime = DateTime.Now;
                                    lastB = adjustedAngle;
                                }
                            }
                        }

                        else
                        {
                            //Console.WriteLine("Invalid XYZ coordinates, skipping move command.");
                        }
                    }

                    // Draw the (0, 0, 1) point
                    var pixelCoordinates = ProjectPointToPixel(depthIntrinsics, point3D);

                    float[] robot3D = { (float)robotX, (float)robotY, (float)robotZ };
                    var robotPixel = ProjectPointToPixel(depthIntrinsics, robot3D);

                    Cv2.Circle(colorMat, new OpenCvSharp.Point(pixelCoordinates[0], pixelCoordinates[1]), 5, Scalar.Blue, -1); // Blue circle for (0, 0, 1)
                    Cv2.Circle(colorMat, new OpenCvSharp.Point(robotPixel[0], robotPixel[1]), 5, Scalar.Green, -1); // Green circle for robot XYZ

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


        private static void TextileSensorCommunication()
        {
            serialPort = new SerialPort(SensorPortName, SensorBaudRate, Parity.None, 8, StopBits.One);
            //serialPort.DataReceived += SerialPort_DataReceived;
            serialPort.ReadTimeout = 500;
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
            //Console.WriteLine("Response 1: " + BitConverter.ToString(response1, 0, readBytes1));

            // Command 2
            byte checksum2 = (byte)((0x44 + 0x02 + 0x03 + 0x00 + 0x00 + 0x01) & 0xFF);
            byte[] cmd2 = new byte[] { 0x44, 0x02, 0x03, checksum2, 0x00, 0x00, 0x01 };
            serialPort.Write(cmd2, 0, cmd2.Length);
            Thread.Sleep(50);
            byte[] response2 = new byte[7];
            int readBytes2 = serialPort.Read(response2, 0, 7);
            //Console.WriteLine("Response 2: " + BitConverter.ToString(response2, 0, readBytes2));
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

                        adjustedCh0 = Math.Max(0, adjustedCh0);
                        adjustedCh1 = Math.Max(0, adjustedCh1);

                        totalLoad = adjustedCh0 + adjustedCh1;

                        if (goforward)
                        {
                            // ---- Tilt State Machine Logic ----

                            switch (tiltState)
                            {
                                case TiltCorrectionState.None:
                                    //SendCommand("CMD Active true");
                                    //SendCommand("CMD MotionTypeCartTool");


                                    if (baselineReady && totalLoad > loadThreshold)
                                    {
                                        normCh0 = adjustedCh0 / totalLoad;
                                        normCh1 = adjustedCh1 / totalLoad;

                                        double expected = 0.5;
                                        if (Math.Abs(normCh0 - expected) > tiltTolerance)
                                        {
                                            tiltState = TiltCorrectionState.StartCorrection;
                                            correctionStartTime = DateTime.Now;

                                            zMotion = -5;
                                            yMotion = 0;

                                            MoveCartTool(yMotion, zMotion);
                                            atContact = true; //trigger readpos

                                            if (atContact)
                                            {
                                                Xcontact = currentX;
                                                Zcontact = currentZ;
                                                atContact = false;
                                                positionUpdated = false;
                                                Console.WriteLine($"at Contact: {Xcontact}, {Zcontact}");

                                            }
                                        }
                                        else
                                        {
                                            // Load is even
                                            zMotion = 0;
                                            yMotion = 0;
                                            MoveCartTool(yMotion, zMotion);
                                            Console.WriteLine("Load is even.");
                                            moving = false;
                                            goforward = false;
                                        }


                                    }
                                    else
                                    {
                                        // No load case
                                        zMotion = 10;
                                        yMotion = 0;
                                        MoveCartTool(yMotion, zMotion);
                                        Console.WriteLine("No load.");
                                    }
                                    break;

                                case TiltCorrectionState.StartCorrection:
                                    if ((DateTime.Now - correctionStartTime).TotalMilliseconds > 1000)
                                    {
                                        tiltState = TiltCorrectionState.MoveX;
                                        correctionStartTime = DateTime.Now;

                                        zMotion = 0;
                                        yMotion = 0;

                                        atTilt = true;

                                        if (atTilt)
                                        {
                                            Xtilt = currentX;
                                            Ztilt = currentZ;
                                            atTilt = false;
                                            positionUpdated = false;
                                        }


                                        Console.WriteLine($"At Tilt: X = {Xtilt}, Z = {Ztilt}");
                                        MoveCartTool(yMotion, zMotion);
                                    }
                                    // else: do nothing, just wait — don’t re-send motion
                                    break;

                                case TiltCorrectionState.MoveX:
                                    if ((DateTime.Now - correctionStartTime).TotalMilliseconds > 1000)
                                    {
                                        tiltState = TiltCorrectionState.GetEndPos;
                                        correctionStartTime = DateTime.Now;

                                        zMotion = 0;
                                        yMotion = (normCh0 < normCh1) ? -5 : 5; //will be sent as x anyway. change name later
                                        Console.WriteLine($"Y Correction Tap: {(yMotion == 5 ? "Left" : "Right")}");
                                        MoveCartTool(yMotion, zMotion);

                                        tiltDirectionIsCh0 = (normCh0 > normCh1) ? true : false;
                                        Console.WriteLine($"Tilt Direction towards Cho? {tiltDirectionIsCh0}");
                                    }
                                    // else: do nothing, just wait — don’t re-send motion
                                    break;

                                case TiltCorrectionState.GetEndPos:
                                    if ((DateTime.Now - correctionStartTime).TotalMilliseconds > 300)
                                    {
                                        tiltState = TiltCorrectionState.DoAngleCompensation;
                                        correctionStartTime = DateTime.Now;

                                        zMotion = 0;
                                        yMotion = 0;

                                        atEnd = true;

                                        if (atEnd)
                                        {
                                            Xend = currentX;
                                            Yend = currentY;
                                            Zend = currentZ;
                                            atEnd = false;
                                            positionUpdated = false;
                                        }

                                        Console.WriteLine($"at End: {Xend}, {Zend}");
                                        MoveCartTool(yMotion, zMotion);
                                    }
                                    // else: do nothing, just wait — don’t re-send motion
                                    break;

                                case TiltCorrectionState.DoAngleCompensation:
                                    if ((DateTime.Now - correctionStartTime).TotalMilliseconds > 300)
                                    {
                                        //double zDisp = Math.Sqrt(((Math.Abs(Zcontact - Ztilt)) * (Math.Abs(Zcontact - Ztilt))) + ((Math.Abs(Xcontact - Xtilt)) * (Math.Abs(Xcontact - Xtilt))));
                                        //double xDisp = Math.Sqrt(((Math.Abs(Zend - Ztilt)) * (Math.Abs(Zend - Ztilt))) + ((Math.Abs(Xend - Xtilt)) * (Math.Abs(Xend - Xtilt))));
                                        double zDisp = Math.Sqrt(Math.Pow(Zcontact - Ztilt, 2) + Math.Pow(Xcontact - Xtilt, 2)) + 20;
                                        double xDisp = Math.Sqrt(Math.Pow(Zend - Ztilt, 2) + Math.Pow(Xend - Xtilt, 2));

                                        double newAngleRad = Math.Atan(xDisp / zDisp);
                                        double newAngleDeg = newAngleRad * (180 / Math.PI);

                                        if (tiltDirectionIsCh0)
                                        {
                                            lastB = lastB + newAngleDeg;
                                        }

                                        else { lastB = lastB - newAngleDeg; }

                                        SendCoordinatesToIrc(Xend, Yend, Zend, lastB);


                                        //In that case, add if statement if reach y pos
                                        tiltState = TiltCorrectionState.None;
                                        Console.WriteLine($"Tilt angle: {newAngleDeg}, Current Angle: {lastB}");
                                        //MoveCartTool(yMotion, zMotion);
                                    }
                                    break;
                            }
                        }
                    }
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

        private static void SendCoordinatesToIrc(double x, double y, double z, double C)
        {
            // Constant ABC values
            const double A = 0;
            const double B = -180;
            //const double C = 36; //10-20 method
            //double C = TargetAngle;

            SendCommand("CMD Active true");

            string moveCommand = $"CMD Move Cart {x} {y} {z} {A} {-C} {B} 0 0 0 40";
            SendCommand(moveCommand);
            //moving = true; // Mark as moving when a move command is sent
            //
            //Console.WriteLine(moveCommand);
            //Console.WriteLine(moving);

        }

        private static void MoveCartTool(double y, double z)
        {
            if (y == lastCartY && z == lastCartZ)
                return;

            lastCartY = y;
            lastCartZ = z;
            SendCommand("CMD Active true");
            SendCommand("CMD MotionTypeCartTool");
            string moveCommand = $"ALIVEJOG {y} 0.0 {z} 0.0 0.0 0.0 0.0 0.0 0.0"; //X-axis pala
            SendCommand(moveCommand);
            //moving = true; // Mark as moving when a move command is sent
            //Console.WriteLine(moveCommand);
            //Console.WriteLine(moving);

        }

        private static void SendCommand(string command)
        {
            string fullCommand = $"CRISTART 0 {command} CRIEND\n";
            byte[] data = Encoding.ASCII.GetBytes(fullCommand);
            stream?.Write(data, 0, data.Length);
            //Console.WriteLine(fullCommand);
        }

        public void ReadPos()
        {
            if (!flagConnected)
            {
                flagStopRequest = false;
                flagConnected = true;

                if (commThread == null)
                {
                    commThread = new Thread(ReadLoop);
                    commThread.Priority = ThreadPriority.Normal;
                    commThread.Name = "ReadLoop";
                    System.Globalization.CultureInfo culInf = new System.Globalization.CultureInfo("en-US");   // um Zahlen mit . zu trennen
                    commThread.CurrentCulture = culInf;
                    commThread.Start();
                    //Console.WriteLine("hello");
                }
            }

            else
            {
                string msg = "Cannot reconnect - already connected!";
                //log.ErrorFormat(msg);
                //System.Windows.Forms.MessageBox.Show(msg, "Connection Error");
            }
        }

        void ReadLoop()
        {
            flagThreadReadRunning = true;
            try
            {
                //tcpClient = new TcpClient();
                //tcpClient.Connect("127.0.0.1", 3920);       // establish a connection on port 3920
                stream = tcpClient.GetStream();
                stream.ReadTimeout = 100;
                //log.InfoFormat("Interface: connected to {0}:{1}", IPAddress, Port);
                System.Threading.Thread.Sleep(100);
                byte[] buffer = new byte[4096];
                //log.DebugFormat("ReadLoop started...");

                const int timeoutSeconds = 10;
                DateTime lastMessageTime = DateTime.Now;
                DateTime timeStarted = DateTime.Now;
                bool gotMessage = false;

                // Main read loop
                while (!flagStopRequest && tcpClient.Connected && (DateTime.Now.Subtract(lastMessageTime).TotalSeconds < timeoutSeconds))
                {
                    if (stream.DataAvailable)
                    {
                        try
                        {
                            for (int i = 0; i < 4096; i++)
                                buffer[i] = 0x00;

                            //********************** Read Loop *******************************************
                            // CRISTART 1234 msgtype content CRIEND
                            // wait for "CRISTART" and then read until "CRIEND"
                            bool gotStart = false;
                            while (stream.DataAvailable && !flagStopRequest)
                            {
                                buffer[0] = buffer[1];
                                buffer[1] = buffer[2];
                                buffer[2] = buffer[3];
                                buffer[3] = buffer[4];
                                buffer[4] = buffer[5];
                                buffer[5] = buffer[6];
                                buffer[6] = buffer[7];
                                buffer[7] = (byte)stream.ReadByte();

                                if ((buffer[0] == 'C') && (buffer[1] == 'R') && (buffer[2] == 'I') && (buffer[3] == 'S') && (buffer[4] == 'T') && (buffer[5] == 'A') && (buffer[6] == 'R') && (buffer[7] == 'T'))
                                {
                                    gotStart = true;
                                    break;
                                }
                            }

                            if (gotStart)
                            {
                                // read the content until CRIEND
                                bool gotEnd = false;
                                int cnt = 8;
                                while (true)
                                {
                                    buffer[cnt] = (byte)stream.ReadByte();
                                    cnt++;
                                    if ((buffer[cnt - 6] == 'C') && (buffer[cnt - 5] == 'R') && (buffer[cnt - 4] == 'I') && (buffer[cnt - 3] == 'E') && (buffer[cnt - 2] == 'N') && (buffer[cnt - 1] == 'D'))
                                    {
                                        gotEnd = true;
                                        break;
                                    }
                                }

                                // evaluate the content
                                if (gotEnd)
                                {
                                    string res = Encoding.ASCII.GetString(buffer, 0, cnt);
                                    ParseString(res);

                                    gotMessage = true;
                                    lastMessageTime = DateTime.Now;
                                }
                            }
                        }
                        catch (Exception)
                        {
                            Thread.Sleep(5);
                        }
                    }
                    else
                    {
                        Thread.Sleep(5);
                    }
                }   // end of while()

                // If the CRI server is occupied we are able to connect but will not receive any messages
                if (!gotMessage && DateTime.Now.Subtract(timeStarted).TotalSeconds >= 5) throw new Exception("CRI server did not respond");
            }
            catch (Exception E)
            {
                //log.ErrorFormat("Could not connect to robot controller: {0}", E.Message);
            }

            flagConnected = false;
            flagThreadReadRunning = false;
            flagStopRequest = true;
            commThread = null;
            return;
        }

        private void ParseString(string msg)
        {
            try
            {
                // Split the string into parts
                string[] parts = msg.Split(' ');
                if ((parts.Length < 3) || (parts[0] != "CRISTART")) return;     // Check for the correct start token

                // The start token is followed by the command number and the message type
                string msgType = parts[2];

                if (msgType == "STATUS")
                {
                    ParseStatusString(msg);
                    //if (!flagHideBasicStatusMessages) log.Info(msg);
                    return;
                }

                // Program done: CRISTART sCnt EXECACK cmdNr progNr CRIEND



            }
            catch (Exception) { }
        }



        /// <summary>
        /// Parses a STATUS message
        /// </summary>
        /// <param name="msg">CRI message</param>
        private void ParseStatusString(string msg)
        {
            try
            {
                //CRISTART 1234 STATUS MODE joint                            parts[0] to parts[4]
                //POSJOINTSETPOINT 1.00 2.00 3.00 …. 15.00 16.00        parts[5] to parts[21]
                //POSJOINTCURRENT 1.00 2.00 3.00 …. 15.00 16.00         parts[22] to parts[38]
                //POSCARTROBOT 10.0 20.0 30.0 0.00 90.00 0.00           parts[39] to parts[45]
                //POSCARTPLATFORM 10.0 20.0 180.00                      parts[46] to parts[49]
                //OVERRIDE 80.0                                         parts[50] to parts[51]
                //DIN 0 DOUT 0                                          parts[52] to parts[55]
                //ESTOP 3 SUPPLY 13.2 CURRENTALL 2.6                    parts[56] to parts[61]
                //CURRENTJOINTS 0.1 0.2 …  1.5 1.6                      parts[62] to parts[78]
                //ERROR no_error 8 8 8 … 8 8 8                          parts[79] to parts[97]
                //KINSTATE 3 CRIEND                                        parts[99]

                string[] parts = msg.Split(' ');
                if ((parts.Length < 3) || (parts[0] != "CRISTART")) return;
                int nr = int.Parse(parts[1]);

                statusCnt = int.Parse(parts[1]);
                string mode = parts[4];
                int kinState = 0;

                System.Globalization.CultureInfo culInf = System.Globalization.CultureInfo.InvariantCulture;

                // Robot arm set point values
                for (int i = 6; i <= 12; i++)
                {
                    posJointsSetPoint[i - 6] = double.Parse(parts[i], culInf);
                }

                // Robot arm current values
                for (int i = 23; i <= 29; i++)
                {
                    posJointsCurrent[i - 23] = double.Parse(parts[i], culInf);
                }

                // Cartesian position
                for (int i = 40; i <= 45; i++)
                {
                    posCartesian[i - 40] = double.Parse(parts[i], culInf);
                }

                double mappedRobotX = Map(posCartesian[0], -50, 550, -3.0, 3.0);
                double mappedRobotY = Map(posCartesian[2], 100, 500, 2.0, -2.0);
                double mappedRobotZ = Map(posCartesian[1], -100, 200, 0.0, 3.0);

                robotX = mappedRobotX;
                robotY = mappedRobotY;
                robotZ = mappedRobotZ;

                //Console.WriteLine($"Robot XYZ: [X: {robotX:0.0}, Y: {robotY:0.0}, Z: {robotZ:0.0}]");

                CheckPos();
                currentX = posCartesian[0];
                currentY = posCartesian[1];
                currentZ = posCartesian[2];
                currentB = posCartesian[4];
                positionUpdated = true;

            }
            catch (Exception ex)
            {
                //log.ErrorFormat("Error parsing server answer: {0}", ex.Message);
            }
        }

        public void CheckPos()
        {

            double xdiff = Math.Abs(posCartesian[0] - lastX);
            double ydiff = Math.Abs(posCartesian[1] - lastY);
            double zdiff = Math.Abs(posCartesian[2] - lastZ);

            if (xdiff < 10 &&
                    ydiff < 10 &&
                    zdiff < 10)
            {
                //nasionXYZUpdated = false;
                moving = false;
                //goforward = true;
                //Thread.Sleep(1000);
            }

        }

        private void PrintCmd()
        {
            Console.WriteLine($"Robot XYZ: [X: {posCartesian[0]:0.0}, Y: {posCartesian[1]:0.0}, Z: {posCartesian[2]:0.0}]");
            Console.WriteLine($"Nasion XYZ: [X: {lastX:0.0}, Y: {lastY:0.0}, Z: {lastZ:0.0}]");
            //Console.WriteLine($"Nasion XYZ: [X: {x:0.0}, Y: {y:0.0}, Z: {z:0.0}]");
        }

        private static void MovementChecker(DateTime lastMovementTime)
        {
            if (!moving && (DateTime.Now - lastMovementTime).TotalSeconds >= 5)
            {
                goforward = true;
                moving = true;
                //Console.WriteLine("System will move forward.");
                //SendCommand("CMD Active true");
                //SendCommand("CMD MotionTypeCartTool");
                //TextileSensorCommunication();
                //sensorThread = new Thread(new ThreadStart(TextileSensorCommunication));
                //sensorThread.Start();
            }
            else
            {
                //Console.WriteLine($"{DateTime.Now} : {lastMovementTime}");
            }
            //add condition here that is moving is false for 3 seconds, ready becomes true
            //if ready, proceeds to movecarttool forward
        }
    }
}
