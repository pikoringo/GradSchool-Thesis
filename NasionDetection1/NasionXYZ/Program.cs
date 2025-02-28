using System;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Intel.RealSense;
using DlibDotNet;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.Serialization;

namespace NasionXYZ
{
    class Program
    {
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

            //var depthIntrinsics = depthProfile.GetIntrinsics();
            var faceDetector = Dlib.GetFrontalFaceDetector();
            var shapePredictor = ShapePredictor.Deserialize(shapePredictorPath);
            // Set the point (0, 0, 1) in 3D space
            float[] point3D = { 0.0f, 0.0f, 1.0f };

            while (true)
            {
                using var frameset = pipeline.WaitForFrames();

                // Access color and depth frames directly
                var colorFrame = frameset.FirstOrDefault(f => f is VideoFrame && f.Profile.Stream == Intel.RealSense.Stream.Color) as VideoFrame;
                var depthFrame = frameset.FirstOrDefault(f => f is DepthFrame && f.Profile.Stream == Intel.RealSense.Stream.Depth) as DepthFrame;

                if (colorFrame == null || depthFrame == null)
                    continue;

                var colorMat = new Mat(colorFrame.Height, colorFrame.Width, MatType.CV_8UC3);
                colorFrame.CopyTo(colorMat.Data);

                var depthIntrinsics = depthFrame.Profile.As<VideoStreamProfile>().GetIntrinsics();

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
                    }

                    var nasion = landmarks[27];

                    // Apply noise filtering
                    var depthValue = depthFrame.GetDistance((int)nasion.X, (int)nasion.Y);

                    // Check for valid depth values
                    if (float.IsNaN(depthValue) || float.IsInfinity(depthValue) || depthValue < 0.1f || depthValue > 5.0f)
                    {
                        Console.WriteLine("Invalid depth value. Using previous valid depth data.");
                    }
                    else
                    {
                        // Apply depth smoothing if necessary
                        var smoothedDepth = SmoothDepth(depthFrame, nasion.X, nasion.Y);
                        var nasion3D = DeprojectPixelToPoint(depthIntrinsics, new float[] { (float)nasion.X, (float)nasion.Y }, smoothedDepth);
                        Console.WriteLine($"Nasion Location: X={nasion3D[0]}, Y={nasion3D[1]}, Z={nasion3D[2]}");
                    }

                    // Draw the (0, 0, 1) point
                    var pixelCoordinates = ProjectPointToPixel(depthIntrinsics, point3D);
                    Cv2.Circle(colorMat, new OpenCvSharp.Point(pixelCoordinates[0], pixelCoordinates[1]), 5, Scalar.Blue, -1); // Blue circle for (0, 0, 1)
                    Cv2.Circle(colorMat, nasion, 5, Scalar.Red, 2);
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

        public static float SmoothDepth(DepthFrame depthFrame, float x, float y)
        {
            // Simple averaging of surrounding pixels to smooth the depth value
            int range = 3; // Check 3x3 region around the point
            float totalDepth = 0;
            int count = 0;

            for (int dx = -range; dx <= range; dx++)
            {
                for (int dy = -range; dy <= range; dy++)
                {
                    int px = (int)(x + dx);
                    int py = (int)(y + dy);
                    if (px >= 0 && px < depthFrame.Width && py >= 0 && py < depthFrame.Height)
                    {
                        float depth = depthFrame.GetDistance(px, py);
                        if (!float.IsNaN(depth) && !float.IsInfinity(depth))
                        {
                            totalDepth += depth;
                            count++;
                        }
                    }
                }
            }

            return count > 0 ? totalDepth / count : 0.0f; // Return the average depth, or 0 if no valid depth found
        }

    }
}
