using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using Intel.RealSense;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using DlibDotNet;

namespace RealSenseNasionTracking
{
    class Program
    {
        static void Main(string[] args)
        {
            // Path to the shape predictor model
            string shapePredictorPath = "C:\\Users\\Rin\\source\\repos\\NasionDetection1\\shape_predictor_68_face_landmarks.dat"; // Ensure this path is correct

            // Check if the shape predictor model file exists
            if (!File.Exists(shapePredictorPath))
            {
                Console.WriteLine($"Error: {shapePredictorPath} not found.");
                return;
            }

            // Initialize RealSense pipeline
            var pipeline = new Pipeline();
            pipeline.Start();

            // Load the face detector and shape predictor
            var faceDetector = Dlib.GetFrontalFaceDetector();
            var shapePredictor = ShapePredictor.Deserialize(shapePredictorPath);

            while (true)
            {
                // Wait for a coherent frame
                using (var frames = pipeline.WaitForFrames())
                using (var colorFrame = frames.ColorFrame)
                {
                    if (colorFrame == null)
                        continue;

                    int width = colorFrame.Width;
                    int height = colorFrame.Height;

                    // Create a Mat for the color frame
                    var colorMat = new Mat(height, width, MatType.CV_8UC3);

                    // Copy data to a byte array
                    byte[] colorData = new byte[width * height * 3];
                    colorFrame.CopyTo(colorData);

                    // Copy the byte array to the Mat
                    unsafe
                    {
                        fixed (byte* pColorData = colorData)
                        {
                            Marshal.Copy(colorData, 0, (IntPtr)colorMat.DataPointer, colorData.Length);
                        }
                    }

                    // Convert color space from RGB to BGR
                    Cv2.CvtColor(colorMat, colorMat, ColorConversionCodes.RGB2BGR);

                    // Save Bitmap to a temporary file
                    using (var bitmap = BitmapConverter.ToBitmap(colorMat))
                    {
                        var tempFilePath = Path.GetTempFileName() + ".png";
                        bitmap.Save(tempFilePath);

                        // Load the image using DlibDotNet from the file path
                        var dlibImage = Dlib.LoadImage<RgbPixel>(tempFilePath);

                        // Detect faces in the frame
                        var faces = faceDetector.Operator(dlibImage);

                        foreach (var face in faces)
                        {
                            // Detect facial landmarks
                            var shape = shapePredictor.Detect(dlibImage, face);
                            var landmarks = new List<OpenCvSharp.Point>();

                            for (uint i = 0; i < shape.Parts; i++)
                            {
                                var point = shape.GetPart(i);
                                landmarks.Add(new OpenCvSharp.Point(point.X, point.Y));
                            }

                            // Nasion (landmark index 27 in 68-point model)
                            var nasion = landmarks[27];


                            // Draw a circle on the nasion
                            Cv2.Circle(colorMat, nasion, 5, Scalar.Red, 2);
                        }

                        // Display the frame
                        Cv2.ImShow("Color Frame", colorMat);
                        Cv2.WaitKey(1);

                        // Clean up
                        File.Delete(tempFilePath);
                    }
                }
            }
        }
    }
}
