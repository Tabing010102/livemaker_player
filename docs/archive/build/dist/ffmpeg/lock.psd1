@{
    Version = '9.1'
    Tag = 'n9.1'
    Commit = '74e4393595cf2b5857f0da925c4e0dd74ea306e5'
    SigningKey = 'FCF986EA15E6E293A5644F10B4322F04D67658D8'
    ToolchainCommit = 'b00934e5a47f4cb9c096d47c9eee488730994c67' # w64devkit v2.11.0
    Toolchain = 'w64devkit-x64-2.11.0.7z.exe'
    Assembler = 'nasm-2.16.03-win64.zip'
    Sources = @('ffmpeg-9.1.tar.xz', 'ffmpeg-9.1.tar.xz.asc', 'gcc-16.2.0.tar.xz',
        'mingw-w64-v14.0.0.tar.bz2', 'w64devkit-b00934e5.tar.gz')
    Inputs = @{
        'ffmpeg-9.1.tar.xz' = @('https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz',
            '1a4d394ae63d190a526cd052eb4415c156b5c5e2df37efab41a7de0b8fde2433')
        'ffmpeg-9.1.tar.xz.asc' = @('https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz.asc',
            '8c0bf6017492434e11766c6cc841b30e4a6b31e896eaf813de0acd05757fd50e')
        'w64devkit-x64-2.11.0.7z.exe' = @('https://github.com/skeeto/w64devkit/releases/download/v2.11.0/w64devkit-x64-2.11.0.7z.exe',
            '54c2bb9962e8a30c8270e34c5efc3d5fee579f53087fa7d435b95fbba2af7b2b')
        'nasm-2.16.03-win64.zip' = @('https://www.nasm.us/pub/nasm/releasebuilds/2.16.03/win64/nasm-2.16.03-win64.zip',
            '3ee4782247bcb874378d02f7eab4e294a84d3d15f3f6ee2de2f47a46aa7226e6')
        # Exact GCC/MinGW source digests from the pinned toolchain's Dockerfile.
        'gcc-16.2.0.tar.xz' = @('https://ftp.gnu.org/gnu/gcc/gcc-16.2.0/gcc-16.2.0.tar.xz',
            'e6738e29597f733270731aa90600f37ffdc045079dfc27ec7e8192cc81085c3e')
        'mingw-w64-v14.0.0.tar.bz2' = @('https://downloads.sourceforge.net/project/mingw-w64/mingw-w64/mingw-w64-release/mingw-w64-v14.0.0.tar.bz2',
            '6eaf921d9eb987d3820b364ea9775bc19b965ec81490b6fdd716526c28e1995c')
        'w64devkit-b00934e5.tar.gz' = @('https://codeload.github.com/skeeto/w64devkit/tar.gz/b00934e5a47f4cb9c096d47c9eee488730994c67',
            '2d15964f476723adbf2064a9adb464d0c7cff28f5cfff287de4eacbdc2233381')
    }
    Payload = @{
        'media/ffmpeg.exe' = '38fc5dfe25bdabf9211a43a7ec4c6bcf0cdb5111cf02ff91c2a7057ff6bc8a07'
        'media/ffprobe.exe' = '797fd78592a7f1ac5b1a18c5000a87611c214cc0f4fe4846fecd683873d44d57'
        'media/avcodec-63.dll' = 'd7175cd4f364350c236029891b6b4a0247e7c636dd5b0c6904542a59124628fd'
        'media/avfilter-12.dll' = 'b3f7190ec40120c5aceb260d5972cf8630617e68342f633e55e2fb55604f6d4f'
        'media/avformat-63.dll' = 'd0d8d32de661fd014e7ad82d023e3b681a5c2791f00c7052c0e2d33e2ecb4bdc'
        'media/avutil-61.dll' = '7bd2d6dd5c6d84b5431f88af5e315c66047b1635e11efcffdaf9a5ee992af8bd'
        'media/swresample-7.dll' = '84ac73a2d7ffaa828265a7e74eae6b8724702d25ceacd5232efd1966abf0f705'
        'media/swscale-10.dll' = '883f4b927e3f4c1c02910a09a71b8de6b02d9692b6834c0b9276e7d4c0389dc5'
        'licenses/ffmpeg/COPYING.LGPLv2.1' = '246041b6ecf9bc32d718a62c57877c78b5eb397b6467e74ed7ae2626ab189c30'
        'licenses/ffmpeg/LICENSE.md' = 'e6dc72d5665a1ebd6dcc841de59278dad4ca77ecc47b03f1064a55c3e9ea8bb8'
        'licenses/ffmpeg/COPYING.MinGW-w64-runtime.txt' = 'ecff91ddb5799c8b79a4bdb576921b9c3e2989783fd1944527e8eb9b41a5ff5f'
        'licenses/ffmpeg/COPYING.RUNTIME' = '9d6b43ce4d8de0c878bf16b54d8e7a10d9bd42b75178153e3af6a815bdc90f74'
        'licenses/ffmpeg/build.txt' = 'be9fb4cae09b06817f5cbd7b81d2f423f1bcbd62b995bd8bc81f43a55096344b'
        'licenses/ffmpeg/embedded-NOTICES.txt' = 'b372b88e4be2e6285831e5d8fc8b25f0163a3bde196906527103bef44968f52b'
    }
}
