# Generate the small iOS UI test project outside the Unity tree.
require 'fileutils'
require 'xcodeproj'

out = File.expand_path(ARGV.fetch(0))
team = ENV.fetch('SANDTRAY_DEVELOPMENT_TEAM')
FileUtils.mkdir_p(out)
project = Xcodeproj::Project.new(File.join(out, 'SandtrayPhysicalQA.xcodeproj'))
target = project.new_target(:ui_test_bundle, 'SandtrayPhysicalQA', :ios, '16.0')
source = File.join(out, 'SandtrayPhysicalQA.swift')
FileUtils.cp(File.join(__dir__, 'SandtrayPhysicalQA.swift'), source)
target.source_build_phase.add_file_reference(project.main_group.new_file(source))
target.build_configurations.each do |cfg|
  cfg.build_settings.merge!({
    'GENERATE_INFOPLIST_FILE' => 'YES', 'DEVELOPMENT_TEAM' => team,
    'CODE_SIGN_STYLE' => 'Automatic', 'SWIFT_VERSION' => '5.0',
    'PRODUCT_BUNDLE_IDENTIFIER' => 'com.mahanshiran.sandtray.physicalqa',
    'TARGETED_DEVICE_FAMILY' => '1,2',
  })
end
project.save
scheme = Xcodeproj::XCScheme.new
scheme.add_build_target(target)
scheme.add_test_target(target)
scheme.save_as(project.path, 'SandtrayPhysicalQA')
