/* Birth: October 2024
 * Gets midpoint between ears and visually connects with nasion point.
 * Computation to get perpendicular line to nasion line but is inaccurate as of Oct 31 2024
 * 
 */
using System;
using System.Collections.Generic;
using System.Drawing; // This will be for System.Drawing.Point
using System.IO;
using Intel.RealSense;
using OpenCvSharp;
using DlibDotNet;
using OpenCvSharp.Extensions;

namespace HeadPose
{
    class Program
    {
        // Define model points (3D coordinates)
        static Vec3f[] modelPoints = new Vec3f[]
        {
            new Vec3f(0.0f, 0.0f, 0.0f), // Nasion
            new Vec3f(-0.1f, 0.0f, 0.0f), // Left ear
            new Vec3f(0.1f, 0.0f, 0.0f) // Right ear
        };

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
                    var landmarks = new List<DlibDotNet.Point>(); // Use Dlib's Point type

                    for (uint i = 0; i < shape.Parts; i++)
                    {
                        var point = shape.GetPart(i);
                        landmarks.Add(new DlibDotNet.Point(point.X, point.Y)); // Fully qualify Dlib's Point
                    }

                    // Nasion (landmark index 27 in 68-point model)
                    var nasion = landmarks[27];
                    // Left ear (landmark index 1)
                    var leftEar = landmarks[1];
                    // Right ear (landmark index 15)
                    var rightEar = landmarks[15];

                    // Get depth values
                    float depthNasion = depthFrame.GetDistance((int)nasion.X, (int)nasion.Y);
                    float depthLeftEar = depthFrame.GetDistance((int)leftEar.X, (int)leftEar.Y);
                    float depthRightEar = depthFrame.GetDistance((int)rightEar.X, (int)rightEar.Y);

                    if (float.IsInfinity(depthNasion) || float.IsNaN(depthNasion) ||
                        float.IsInfinity(depthLeftEar) || float.IsNaN(depthLeftEar) ||
                        float.IsInfinity(depthRightEar) || float.IsNaN(depthRightEar))
                    {
                        Console.WriteLine("Invalid depth value.");
                        continue;
                    }

                    // Deproject points to 3D
                    var nasion3D = DeprojectPixelToPoint(depthIntrinsics, new float[] { (float)nasion.X, (float)nasion.Y }, depthNasion);
                    var leftEar3D = DeprojectPixelToPoint(depthIntrinsics, new float[] { (float)leftEar.X, (float)leftEar.Y }, depthLeftEar);
                    var rightEar3D = DeprojectPixelToPoint(depthIntrinsics, new float[] { (float)rightEar.X, (float)rightEar.Y }, depthRightEar);

                    // Midpoint of ears in 3D
                    var midpoint3D = new float[]
                    {
                        (leftEar3D[0] + rightEar3D[0]) / 2,
                        (leftEar3D[1] + rightEar3D[1]) / 2,
                        (leftEar3D[2] + rightEar3D[2]) / 2
                    };


                    // Vector from nasion to midpoint (for reference axis)
                    var nasionToMidpointVector = new float[]
                    {
                        midpoint3D[0] - nasion3D[0],
                        midpoint3D[1] - nasion3D[1],
                        midpoint3D[2] - nasion3D[2]
                    };

                    float nasionToMidpointLength = CalculateDistance(nasion3D, midpoint3D);
                    float oppositeSide = nasion3D[1] - midpoint3D[1];
                    // Calculate the angle in radians
                    float angleInRadians = MathF.Asin(oppositeSide / nasionToMidpointLength);

                    float perpendicularA = MathF.Sqrt(
                        nasionToMidpointVector[0] * nasionToMidpointVector[0] +
                        nasionToMidpointVector[2] * nasionToMidpointVector[2]
                    );

                    float perpendicularY = (perpendicularA)/(MathF.Tan(angleInRadians));

                    // Calculate a perpendicular vector for the "z-axis" at midpoint by flipping and adjusting coordinates
                    var perpendicularVector = new float[]
                    {
                        nasionToMidpointVector[0],
                        perpendicularY,
                        nasionToMidpointVector[2]
                    };

                    float scale = 1 / perpendicularVector[1];
                    float xPrime = perpendicularVector[0] * scale;
                    float zPrime = perpendicularVector[2] * scale;
                    //Console.WriteLine($"x' = {xPrime}, z' = {zPrime}");

                    var perpPoint = new float[]
                    {
                        xPrime, 1, zPrime
                    };

                    // Convert radians to degrees if needed
                    float angleInDegrees = angleInRadians * (180.0f / MathF.PI);

                    // Print the angle
                    Console.WriteLine($"Nasion X: {nasion3D[0]}  Nasion Y: {nasion3D[1]}  Nasion Z: {nasion3D[2]}");
                    Console.WriteLine($"Midpoint X: {midpoint3D[0]}  Midpoint Y: {midpoint3D[1]}  Midpoint Z: {midpoint3D[2]}");
                    Console.WriteLine($"Perp X: {perpPoint[0]}  Perp Y: {perpPoint[1]}  Perp Z: {perpPoint[2]}");
                    Console.WriteLine($"Angle of the nasion line in reference to the midpoint: {angleInDegrees} degrees");

                    // Normalize the perpendicular vector for uniform scaling
                   
                    // Project 3D points back to 2D
                    var nasion2D = ProjectPointTo2D(depthIntrinsics, nasion3D);
                    var leftEar2D = ProjectPointTo2D(depthIntrinsics, leftEar3D);
                    var rightEar2D = ProjectPointTo2D(depthIntrinsics, rightEar3D);
                    var midpoint2D = ProjectPointTo2D(depthIntrinsics, midpoint3D);
                    //var topOfHead2D = ProjectPointTo2D(depthIntrinsics, perpendicularVector);

                    // Draw axis lines in 3D
                    Cv2.Line(colorMat, new OpenCvSharp.Point(leftEar2D[0], leftEar2D[1]), new OpenCvSharp.Point(rightEar2D[0], rightEar2D[1]), new Scalar(255, 0, 0), 2);
                    //Cv2.Line(colorMat, new OpenCvSharp.Point(nasion2D[0], nasion2D[1]), new OpenCvSharp.Point(midpoint2D[0], midpoint2D[1]), new Scalar(255, 0, 0), 2);
                    //Cv2.Line(colorMat, new OpenCvSharp.Point(midpoint2D[0], midpoint2D[1]), new OpenCvSharp.Point(perpPoint[0], perpPoint[1]), new Scalar(0, 255, 0), 2);

                    // Draw a circle at the intersection point of the "T" (nasion)
                    //Cv2.Circle(colorMat, new OpenCvSharp.Point(midpoint2D[0], midpoint2D[1]), 5, new Scalar(0, 255, 0), -1);

                    // Display landmark points
                    Cv2.Circle(colorMat, new OpenCvSharp.Point(nasion.X, nasion.Y), 3, new Scalar(0, 0, 255), -1); // Nasion
                    Cv2.Circle(colorMat, new OpenCvSharp.Point(leftEar.X, leftEar.Y), 3, new Scalar(0, 0, 255), -1); // Left Ear
                    Cv2.Circle(colorMat, new OpenCvSharp.Point(rightEar.X, rightEar.Y), 3, new Scalar(0, 0, 255), -1); // Right Ear
                    Cv2.Circle(colorMat, new OpenCvSharp.Point(midpoint2D[0], midpoint2D[1]), 3, new Scalar(0, 0, 255), -1);

                    // Show the result
                    Cv2.ImShow("Head Pose Estimation", colorMat);
                }

                if (Cv2.WaitKey(1) == 'q')
                {
                    break;
                }
            }

            pipeline.Stop();
        }

        static float[] DeprojectPixelToPoint(Intrinsics intrinsics, float[] pixel, float depth)
        {
            float[] point3D = new float[3];
            point3D[0] = (pixel[0] - intrinsics.ppx) / intrinsics.fx * depth;
            point3D[1] = (pixel[1] - intrinsics.ppy) / intrinsics.fy * depth;
            point3D[2] = depth;
            return point3D;
        }

        static float[] ProjectPointTo2D(Intrinsics intrinsics, float[] point3D)
        {
            float[] pixel = new float[2];
            pixel[0] = (point3D[0] * intrinsics.fx / point3D[2]) + intrinsics.ppx;
            pixel[1] = (point3D[1] * intrinsics.fy / point3D[2]) + intrinsics.ppy;
            return pixel;
        }
        static float CalculateDistance(float[] pointA, float[] pointB)
        {
            return MathF.Sqrt(
                (pointA[1] - pointB[1]) * (pointA[1] - pointB[1]) +
                (pointA[2] - pointB[2]) * (pointA[2] - pointB[2])
            );
        }
    }
}