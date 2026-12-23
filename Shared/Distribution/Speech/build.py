"""Prepare checked, pinned native dependencies. No acoustic models are downloaded."""
from pathlib import Path
import fcntl
import hashlib
import os
import shutil
import subprocess
import sys
import tarfile
import zipfile

source = Path(__file__).resolve().parent
root = source.parents[1] / 'build/Speech'
downloads = root / 'downloads'
whisper = '7ab15dc88022d2425ad94dcffd8abbf1b6d7018089b4e48d6b40780738e0b445'
sherpa = '2.0.4'


def fetch(name, url, digest):
    path = downloads / name
    if not path.exists() or hashlib.sha256(path.read_bytes()).hexdigest() != digest:
        temp = path.with_suffix('.part')
        subprocess.run(['curl', '-fLsS', '--retry', '2', '-o', temp, url], check=True)
        if hashlib.sha256(temp.read_bytes()).hexdigest() != digest:
            temp.unlink()
            raise ValueError(f'Invalid SHA-256 for {name}')
        temp.replace(path)
    return path


def prepare(runtime):
    archive = fetch('whisper.tar.gz', 'https://codeload.github.com/ggml-org/whisper.cpp/tar.gz/refs/tags/v1.9.6', whisper)
    marker = root / 'whisper/.mobile-input'
    stamp = whisper + hashlib.sha256((source / 'whisper.patch').read_bytes()).hexdigest()
    if not marker.exists() or marker.read_text() != stamp:
        with tarfile.open(archive) as tar:
            tar.extractall(root, filter='data')
        staged = root / 'whisper.cpp-1.9.6'
        subprocess.run(['git', 'apply', source / 'whisper.patch'], cwd=staged, check=True,
                       env={**os.environ, 'GIT_CEILING_DIRECTORIES': str(root)})
        if marker.parent.exists():
            shutil.rmtree(marker.parent)
        staged.rename(marker.parent)
        marker.write_text(stamp)
    fetch('c-api.h', f'https://raw.githubusercontent.com/k2-fsa/sherpa-onnx/v{sherpa}/sherpa-onnx/c-api/c-api.h',
          '584fab7e0a2e5efc2655fcf181f5949bf2fb506fbec0994c042cdf57b3ed277b')
    if runtime == 'android-arm64':
        package = 'org.k2fsa.sherpa.onnx.runtime.android-arm64'
        archive = fetch('android.nupkg', f'https://api.nuget.org/v3-flatcontainer/{package}/{sherpa}/{package}.{sherpa}.nupkg',
                        'b194f44037cb184d61c4bf228db404897c5cda79cee561f6b1a42e92d217f1eb')
        # Keep the app's existing ONNX Runtime, never package a second copy.
        name = 'libsherpa-onnx-c-api.so'
        with zipfile.ZipFile(archive) as zip:
            (root / runtime / name).write_bytes(zip.read('runtimes/android-arm64/native/' + name))
        sdk = Path(os.environ.get('ANDROID_SDK_ROOT') or os.environ.get('ANDROID_HOME') or Path.home() / 'Library/Android/sdk')
        ndk = Path(os.environ.get('ANDROID_NDK_HOME') or max((sdk / 'ndk').glob('[0-9]*'), key=lambda p: tuple(map(int, p.name.split('.')))))
        return [f'-DCMAKE_TOOLCHAIN_FILE={ndk}/build/cmake/android.toolchain.cmake',
                '-DANDROID_ABI=arm64-v8a', '-DANDROID_PLATFORM=android-34', '-DANDROID_STL=c++_static']
    archive = fetch('sherpa.zip', f'https://github.com/k2-fsa/sherpa-onnx/releases/download/xcframework/sherpa-onnx-v{sherpa}-ios-static.xcframework.zip',
                    '4a4e58ea56acfb240003cb2fcf15c88117b3afbc75e779ab7fa12c7a005c8979')
    simulator = runtime == 'iossimulator-arm64'
    slice_name = 'ios-arm64_x86_64-simulator' if simulator else 'ios-arm64'
    with zipfile.ZipFile(archive) as zip:
        (root / runtime / 'sherpa.a').write_bytes(zip.read(f'sherpa-onnx.xcframework/{slice_name}/SherpaOnnxC.framework/SherpaOnnxC'))
    sdk = 'iphonesimulator' if simulator else 'iphoneos'
    return ['-DCMAKE_SYSTEM_NAME=iOS', f'-DCMAKE_OSX_SYSROOT={sdk}', '-DCMAKE_OSX_ARCHITECTURES=arm64',
            '-DCMAKE_OSX_DEPLOYMENT_TARGET=26.0', '-DGGML_METAL=ON', '-DWHISPER_COREML=ON', '-DWHISPER_COREML_ALLOW_FALLBACK=OFF']


def build(runtime):
    if runtime not in ('android-arm64', 'ios-arm64', 'iossimulator-arm64'):
        raise ValueError(runtime)
    output = root / runtime
    output.mkdir(exist_ok=True, parents=True)
    downloads.mkdir(exist_ok=True)
    with (root / '.lock').open('w') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        flags = prepare(runtime)
        subprocess.run(['cmake', '-S', source, '-B', output, '-G', 'Ninja', '-DCMAKE_BUILD_TYPE=Release', '-DBUILD_SHARED_LIBS=OFF', '-DGGML_NATIVE=OFF', '-DGGML_OPENMP=OFF', '-DGGML_CCACHE=OFF', '-DGGML_CPU_ARM_ARCH=armv8-a',
                        f'-DSPEECH_ROOT={root}', *flags], check=True)
        subprocess.run(['cmake', '--build', output, '--target', 'aeginext_speech', '-j', '8'], check=True)
        if runtime != 'android-arm64':
            libs = sorted((output / 'whisper').rglob('lib*.a'))
            subprocess.run(['xcrun', 'libtool', '-static', '-o', output / 'speech.a',
                            output / 'libaeginext_speech.a', *libs], check=True)


if __name__ == '__main__':
    build(sys.argv[1])
