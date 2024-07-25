# intel RealSense D435

## Depth Camera Setup
1. Connect camera to PC
2. Go to realsense.intel.com/get-started to get RealSense Viewer
3. Alternative: github.com/IntelRealSense/librealsense
	- git clone https://github.com/Microsoft/vcpkg.git
	- cd vcpkg
	- ./bootstrap-vcpkg.sh
	- ./vcpkg integrate install
	- ./vcpkg install realsense2

## OpenCV
1. Download OpenCV (opencv.org)
2. OpenCV 4.10.0 windows was used

## NuGet Packages
1. Intel.RealSense
2. OpenCvSharp4
3. OpenCvSharp4.runtime.win

## CascadeClassifier
1. Install and add to Asstes folder in project
2. current path "C:\\Users\\Rin\\Documents\\GitHub\\GradSchool\\RealSense Test\\RealSense Test\\Assets\\haarcascade_frontalface_default.xml"