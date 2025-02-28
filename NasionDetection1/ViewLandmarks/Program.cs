using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using Intel.RealSense;
using OpenCvSharp;
using DlibDotNet;
using OpenCvSharp.Extensions;

namespace NasionXYZ
{
    class Program
    {

        static float NValidX = 0.0f, NValidY = 0.0f, NValidZ = 0.0f;
        static float IValidX = 0.0f, IValidY = 0.0f, IValidZ = 0.0f;
        static float RValidX = 0.0f, RValidY = 0.0f, RValidZ = 0.0f;
        static float LValidX = 0.0f, LValidY = 0.0f, LValidZ = 0.0f;
        static void Main(string[] args)
        {
            string shapePredictorPath = "C:\\Users\\Rin\\Documents\\GitHub\\GradSchool\\NasionDetection1\\shape_predictor_68_face_landmarks.dat";

            if (!File.Exists(shapePredictorPath))
            {
                Console.WriteLine($"Error: {shapePredictorPath} not found.");
                return;
            }

            using var pipeline = new Pipeline();
            using var config = new Config();
            config.EnableStream(Intel.RealSense.Stream.Color, 640, 480, Format.Bgr8, 30);
            config.EnableStream(Intel.RealSense.Stream.Depth, 640, 480, Format.Z16, 30);

            var profile = pipeline.Start(config);
            var profiles = profile.Streams;
            VideoStreamProfile colorProfile = null;
            VideoStreamProfile depthProfile = null;

            foreach (var p in profiles)
            {
                if (p.Stream == Intel.RealSense.Stream.Color)
                {
                    colorProfile = p.As<VideoStreamProfile>();
                }
                if (p.Stream == Intel.RealSense.Stream.Depth)
                {
                    depthProfile = p.As<VideoStreamProfile>();
                }
            }

            if (colorProfile == null || depthProfile == null)
            {
                Console.WriteLine("Error: Could not find color or depth stream profiles.");
                return;
            }

            var depthIntrinsics = depthProfile.GetIntrinsics();

            var faceDetector = Dlib.GetFrontalFaceDetector();
            var shapePredictor = ShapePredictor.Deserialize(shapePredictorPath);

            while (true)
            {
                using var frames = pipeline.WaitForFrames();
                using var colorFrame = frames.ColorFrame;
                using var depthFrame = frames.DepthFrame;

                if (colorFrame == null || depthFrame == null)
                    continue;

                int width = colorFrame.Width;
                int height = colorFrame.Height;

                var colorMat = new Mat(height, width, MatType.CV_8UC3);
                colorFrame.CopyTo(colorMat.Data);

                using var bitmap = BitmapConverter.ToBitmap(colorMat);
                string tempFilePath = Path.GetTempFileName() + ".png";
                bitmap.Save(tempFilePath);

                using var dlibImage = Dlib.LoadImage<RgbPixel>(tempFilePath);

                var faces = faceDetector.Operator(dlibImage);

                foreach (var face in faces)
                {
                    var shape = shapePredictor.Detect(dlibImage, face);
                    var landmarks = new List<OpenCvSharp.Point>();

                    for (uint i = 0; i < shape.Parts; i++)
                    {
                        var point = shape.GetPart(i);
                        landmarks.Add(new OpenCvSharp.Point(point.X, point.Y));
                        //Cv2.Circle(colorMat, new OpenCvSharp.Point(point.X, point.Y), 2, Scalar.Red, -1);
                    }

                    // Nasion (landmark index 27 in 68-point model)
                    var nasion = landmarks[27];

                    // Points 1 (left jawline) and 17 (right jawline) are at the base of the ears
                    var leftJaw = landmarks[1];
                    var rightJaw = landmarks[15];

                    // Get depth values from RealSense depth frame at these points
                    float depthLeft = depthFrame.GetDistance(leftJaw.X, leftJaw.Y);
                    float depthRight = depthFrame.GetDistance(rightJaw.X, rightJaw.Y);
                    float depthNasion = depthFrame.GetDistance((int)nasion.X, (int)nasion.Y);

                    // If depthValue is invalid, continue using previous valid depth data
                    if (float.IsInfinity(depthNasion) || float.IsNaN(depthNasion))
                    {
                        Console.WriteLine("Invalid depth value. Using previous known values.");
                    }
                    else
                    {
                        // Update last known valid depth value
                        var nasion3D = DeprojectPixelToPoint(depthIntrinsics, new float[] { (float)nasion.X, (float)nasion.Y }, depthNasion);
                        //var leftEar = DeprojectPixelToPoint(depthIntrinsics, new float[] { leftJaw.X, leftJaw.Y }, depthLeft);
                        var rightEar = DeprojectPixelToPoint(depthIntrinsics, new float[] { rightJaw.X, rightJaw.Y }, depthRight);

                        // Estimate Inion location based on Nasion's position
                        var inion3D = EstimateInion(nasion3D, 0.18f); // Assuming head length is ~18cm
                        IValidX = inion3D[0];
                        IValidY = inion3D[1];
                        IValidZ = inion3D[2];

                        NValidX = nasion3D[0];
                        NValidY = nasion3D[1];
                        NValidZ = nasion3D[2];

                        RValidX = rightEar[0];
                        RValidY = rightEar[1];
                        RValidZ = rightEar[2];

                    }

                    // Format XYZ values to 1 decimal place, using last valid values when current values are invalid
                    string NasionX = NValidX.ToString("F1");
                    string NasionY = NValidY.ToString("F1");
                    string NasionZ = NValidZ.ToString("F1");

                    string reX = RValidX.ToString("F1");
                    string reY = RValidY.ToString("F1");
                    string reZ = RValidZ.ToString("F1");

                    Console.WriteLine($"Nasion Location: X={NasionX}, Y={NasionY}, Z={NasionZ}");
                    Console.WriteLine($"Right Ear Location: X={reX}, Y={reY}, Z={reZ}");
                    //Thread.Sleep(1000);

                    // Draw a circle on the nasion
                    Cv2.Circle(colorMat, nasion, 5, Scalar.Red, 2);
                    //Cv2.Circle(colorMat, leftJaw, 5, Scalar.Red, 2);
                    //Cv2.Circle(colorMat, rightJaw, 5, Scalar.Red, 2);

                    var inionPoint = new OpenCvSharp.Point((int)(nasion.X - 100), (int)(nasion.Y + 150)); // Adjust to simulate inion position
                    //Cv2.Circle(colorMat, inionPoint, 5, Scalar.Blue, 2); // This is just for visualization.
                }

                Cv2.ImShow("Color Frame", colorMat);
                Cv2.WaitKey(1);

                File.Delete(tempFilePath);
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

        public static float[] EstimateInion(float[] nasion3D, float headLength)
        {
            float[] inion3D = new float[3];

            // Assuming the inion is at the back of the head, opposite the nasion
            inion3D[0] = nasion3D[0]; // Same X-coordinate (left-right)
            inion3D[1] = nasion3D[1] - (headLength / 2); // Adjust Y-coordinate (down the skull)
            inion3D[2] = nasion3D[2] + headLength; // Move along Z to estimate back of head

            return inion3D;
        }
    }
}
