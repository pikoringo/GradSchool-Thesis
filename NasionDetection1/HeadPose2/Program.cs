/* Birth: November 2024
 * Track hand instead of head
 * For testing actual robot safely
 */

using System;
using Intel.RealSense;
using OpenCvSharp;
using OpenCvSharp.Extensions;

namespace HandTracking
{
    class Program
    {
        static void Main(string[] args)
        {
            // Initialize Intel RealSense pipeline
            using var pipeline = new Pipeline();
            using var config = new Config();
            config.EnableStream(Intel.RealSense.Stream.Color, 640, 480, Format.Bgr8, 30);
            config.EnableStream(Intel.RealSense.Stream.Depth, 640, 480, Format.Z16, 30);

            // Start the RealSense pipeline
            var profile = pipeline.Start(config);
            var device = profile.Device;
            // Get the depth scale without relying on DepthSensor
            var depthSensor = profile.Device.Sensors.FirstOrDefault();
            float depthScale = depthSensor.Options[Option.DepthUnits].Value;

            while (true)
            {
                using var frames = pipeline.WaitForFrames();
                using var colorFrame = frames.ColorFrame;
                using var depthFrame = frames.DepthFrame;

                if (colorFrame == null || depthFrame == null)
                    continue;

                int width = colorFrame.Width;
                int height = colorFrame.Height;

                // Initialize Mat objects for color and depth frames
                var colorMat = new Mat(height, width, MatType.CV_8UC3);
                var depthMat = new Mat(height, width, MatType.CV_16UC1);

                // Copy color and depth frame data to the Mat objects
                colorFrame.CopyTo(colorMat.Data);
                depthFrame.CopyTo(depthMat.Data);

                // Track hand position (call your method here)
                TrackHandPosition(colorMat, depthMat, depthScale);

                // Display the color frame with annotations
                Cv2.ImShow("Hand Tracking", colorMat);

                // Press 'q' to exit
                if (Cv2.WaitKey(1) == 'q')
                {
                    break;
                }
            }

            pipeline.Stop();
        }

        static void TrackHandPosition(Mat colorMat, Mat depthMat, float depthScale)
        {
            // Threshold the depth image to isolate the hand (assume hand is within 0.3 to 0.6 meters)
            var handDepthMin = 0.3f; // Minimum distance (in meters) to consider as hand
            var handDepthMax = 0.6f; // Maximum distance (in meters) to consider as hand

            // Convert depth range to depth units
            ushort minDepth = (ushort)(handDepthMin / depthScale);
            ushort maxDepth = (ushort)(handDepthMax / depthScale);

            // Create binary mask where hand is detected within the depth range
            Mat handMask = new Mat();
            Cv2.InRange(depthMat, minDepth, maxDepth, handMask);

            // Apply contours to locate the hand region
            OpenCvSharp.Point[][] contours;
            HierarchyIndex[] hierarchy;
            Cv2.FindContours(handMask, out contours, out hierarchy, RetrievalModes.External, ContourApproximationModes.ApproxSimple);

            if (contours.Length > 0)
            {
                // Find the largest contour (assuming it’s the hand)
                var handContour = contours[0];
                double maxArea = Cv2.ContourArea(handContour);

                foreach (var contour in contours)
                {
                    double area = Cv2.ContourArea(contour);
                    if (area > maxArea)
                    {
                        maxArea = area;
                        handContour = contour;
                    }
                }

                // Find the center of the hand contour
                var moments = Cv2.Moments(handContour);
                int centerX = (int)(moments.M10 / moments.M00);
                int centerY = (int)(moments.M01 / moments.M00);

                // Get depth at hand center to calculate 3D position
                ushort handDepth = depthMat.At<ushort>(centerY, centerX);
                float handDepthInMeters = handDepth * depthScale;

                // Deproject 2D point to 3D using RealSense intrinsics
                var intrinsics = new Intrinsics(); // Replace with actual intrinsics if available
                float[] hand3D = DeprojectPixelToPoint(intrinsics, new float[] { centerX, centerY }, handDepthInMeters);

                // Draw a circle at the hand center on the color image
                Cv2.Circle(colorMat, new OpenCvSharp.Point(centerX, centerY), 5, Scalar.Red, -1);
                Cv2.PutText(colorMat, $"Hand Position: X={hand3D[0]:F2}, Y={hand3D[1]:F2}, Z={hand3D[2]:F2} m",
                            new OpenCvSharp.Point(10, 30), HersheyFonts.HersheySimplex, 0.5, Scalar.Green);

                Console.WriteLine($"Hand Position (X, Y, Z): ({hand3D[0]:F2}, {hand3D[1]:F2}, {hand3D[2]:F2}) meters");
            }
        }

        static float[] DeprojectPixelToPoint(Intrinsics intrinsics, float[] pixel, float depth)
        {
            // Deproject 2D pixel to 3D point using intrinsics and depth
            float[] point3D = new float[3];
            point3D[0] = (pixel[0] - intrinsics.ppx) / intrinsics.fx * depth;
            point3D[1] = (pixel[1] - intrinsics.ppy) / intrinsics.fy * depth;
            point3D[2] = depth;
            return point3D;
        }
    }
}
