_This project is created by Czaryn Ompico for her Master's Thesis_

# Overview
This system uses facial landmarks to estimate the c3 location of the brain which is sent to the robot arm holding the TMS coil.
Textile capacitance sensors are used to detect human contact and determine the correct angle of the coil in relation to the head.

# Components
* Igus Rebel 5DOF Cobot
* Intel RealSense d435
* Renesas RX130 Microcontroller
---
---

# Libraries
* DlibDotNet
	* download shape_predictor_68_face_landmarks.dat
* Intel.RealSenseWithNativeDll
* OpenCvSharp4
* OpenCvSharp4.Extensions
* OpenCvSharp4.runtime.win
* System.Drawing.Common
* System.IO.Ports